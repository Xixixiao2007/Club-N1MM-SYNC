using System.Diagnostics;
using System.Globalization;
using System.Text;
using ClubN1MM.Client.Installer;

namespace ClubN1MM.Client.Config;

/// <summary>
/// 配置合成的编排层（T5 / SPEC §5.6 / D7）：<b>共享层 + 个人层 → 一份生效的 N1MMLogger.ini</b>。
///
/// <para>对外只有一个动作：<see cref="Synthesize"/>。它按固定顺序把 6 条 AC 走完 ——
/// 定位（AC6）→ 找本机 ini → N1MM 未运行（AC4）→ 读本机 → 白名单命中数 fail-closed →
/// 读共享层 → 合成（AC1/AC2）→ 备份 + 原子替换（AC3/AC5）。</para>
///
/// <para><b>三条硬口径</b>（票尾/Lead 裁定，改之前先看 `.scratch/plans/T5.md` §10）：
/// ① 白名单是<b>模式匹配</b>且命中数 = 0 时**拒绝**（版本漂移防护）；
/// ② 非白名单键**只来自共享层**，本机独有的直接丢弃（隔离）；
/// ③ 任何日志/提示只含路径、段名、键名、计数，<b>绝不含键值</b>（共享层可能带比赛上报密码）。</para>
/// </summary>
public sealed class ConfigSynthesisService
{
    /// <summary>真机（N1MM 自己创建/读写的）文件名，**带空格**。探测时优先。</summary>
    public const string SpacedIniFileName = "N1MM Logger.ini";

    /// <summary>票面字面文件名（无空格）。探测时兜底。</summary>
    public const string DefaultIniFileName = "N1MMLogger.ini";

    /// <summary>临时文件后缀；实际名字是 <c>&lt;ini&gt;.&lt;guid&gt;.tmp</c>（同目录，保证同卷原子改名）。</summary>
    public const string TemporaryFileSuffix = ".tmp";

    private const string BackupInfix = ".bak-";

    /// <summary>备份名重名时最多顺延多少个（防失控循环；真实场景第一次就够）。</summary>
    private const int MaxBackupAttempts = 1000;

    private readonly IN1mmProcessChecker _processChecker;
    private readonly IN1mmUserDirectoryLocator _userDirectoryLocator;
    private readonly IConfigFileSystem _fileSystem;
    private readonly Func<DateTime> _clock;
    private readonly Action<string>? _log;

    /// <param name="processChecker">复用安装链的 <c>N1MM*</c> 进程检查（不重写、不强杀）。</param>
    /// <param name="userDirectoryLocator">UserDir 定位（测试注入，绝不读真注册表）。</param>
    /// <param name="fileSystem">文件读写边界（AC5 的失败注入点）。</param>
    /// <param name="clock">备份时间戳用的时钟；省略即本机当前时间（测试注入固定值）。</param>
    /// <param name="log">诊断日志（只写计数/路径，不写键值）。</param>
    public ConfigSynthesisService(
        IN1mmProcessChecker processChecker,
        IN1mmUserDirectoryLocator userDirectoryLocator,
        IConfigFileSystem fileSystem,
        Func<DateTime>? clock = null,
        Action<string>? log = null)
    {
        _processChecker = processChecker ?? throw new ArgumentNullException(nameof(processChecker));
        _userDirectoryLocator = userDirectoryLocator ?? throw new ArgumentNullException(nameof(userDirectoryLocator));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _clock = clock ?? (() => DateTime.Now);
        _log = log;
    }

    /// <summary>
    /// 把 <paramref name="sharedIniPath"/>（共享层）与本机 ini（个人层）合成，原子写回本机 ini。
    ///
    /// <para>永不抛"合成失败"式异常：一律返回 <see cref="ConfigSynthesisOutcome"/>。
    /// 拒绝/失败时磁盘一个字节都不会变（AC4/AC5 的实质）。</para>
    /// </summary>
    public ConfigSynthesisOutcome Synthesize(string sharedIniPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharedIniPath);
        var stopwatch = Stopwatch.StartNew();

        // ① 定位本机目录（AC6）
        var directory = _userDirectoryLocator.Resolve();
        Log($"配置合成：{directory.Detail}");

        // ② 找本机 ini：真机文件名（带空格）优先，票面字面名兜底
        var iniPath = FindLocalIni(directory.DirectoryPath);
        if (iniPath is null)
        {
            return Refused(
                ConfigSynthesisReason.LocalIniMissing,
                $"在 {directory.DirectoryPath} 找不到 N1MM 的 ini（候选：{SpacedIniFileName} / {DefaultIniFileName}）：{N1mmUserDirectoryLocator.RunOnceHint}",
                directory,
                iniPath: null,
                personalMatches: 0,
                stopwatch.Elapsed);
        }

        // ③ N1MM 未运行（AC4）：只判不问，绝不强杀
        var running = _processChecker.FindRunningN1mmProcess();
        if (running is not null)
        {
            return Refused(
                ConfigSynthesisReason.N1mmRunning,
                $"N1MM 进程正在运行（{running}），已中止配置合成；请先关闭 N1MM 再重试（当前 ini 未被改动）",
                directory,
                iniPath,
                personalMatches: 0,
                stopwatch.Elapsed);
        }

        // ④ 读本机 ini（非 UTF-8 → 拒绝，绝不把乱码写回去）
        var localRead = TryReadText(iniPath);
        if (localRead.Text is null)
        {
            return Refused(
                ConfigSynthesisReason.LocalIniUnreadable,
                localRead.IsEncodingFailure
                    ? $"本机 ini 不是合法的 UTF-8 文本（{iniPath}）：拒绝合成以免写坏配置（原文件未改动）"
                    : $"本机 ini 无法读取（{iniPath}，{localRead.FailureName}）：未做任何改动",
                directory,
                iniPath,
                personalMatches: 0,
                stopwatch.Elapsed);
        }

        // ⑤ 白名单命中数（fail-closed；Lead 裁定：排在**读共享层之前**，先判本机文件）
        var local = IniDocument.Parse(localRead.Text);
        var personalMatches = CountPersonalKeys(local);
        if (personalMatches == 0)
        {
            return Refused(
                ConfigSynthesisReason.WhitelistNotMatched,
                $"本机 ini 白名单命中 0 个键（{iniPath}）：N1MM 可能尚未配置或版本改名；拒绝合成（原文件未改动）",
                directory,
                iniPath,
                personalMatches,
                stopwatch.Elapsed);
        }

        // ⑥ 读共享层
        if (!_fileSystem.FileExists(sharedIniPath))
        {
            return Refused(
                ConfigSynthesisReason.SharedIniMissing,
                $"共享层 ini 不存在（{sharedIniPath}）：拒绝合成（原文件未改动）",
                directory,
                iniPath,
                personalMatches,
                stopwatch.Elapsed);
        }

        var sharedRead = TryReadText(sharedIniPath);
        if (sharedRead.Text is null)
        {
            return Refused(
                ConfigSynthesisReason.SharedIniEmpty,
                $"共享层 ini 不可用（{sharedIniPath}，{sharedRead.FailureName}）：拒绝合成（原文件未改动）",
                directory,
                iniPath,
                personalMatches,
                stopwatch.Elapsed);
        }

        var shared = IniDocument.Parse(sharedRead.Text);
        if (shared.KeyValueCount == 0)
        {
            return Refused(
                ConfigSynthesisReason.SharedIniEmpty,
                $"共享层 ini 没有任何键值行（{sharedIniPath}）：拒绝合成，否则会清空本机全部非白名单键",
                directory,
                iniPath,
                personalMatches,
                stopwatch.Elapsed);
        }

        // ⑦ 合成（AC1/AC2：白名单取本机、非白名单只取共享层、保序保注释）
        var merged = Merge(local, shared);
        var text = IniDocument.Join(merged.Lines, local.NewLine, local.EndsWithNewLine);

        // ⑧ 备份 + 原子替换（AC3/AC5）：先写同目录临时文件，再原子改名换上去。
        //    临时名**每次唯一**：托盘常驻与用户手动可能同时合成；固定名会让两个实例写同一个
        //    临时文件，字节交错后把半份内容换上去 —— 那就直接违反"绝不留半个文件"（AC5）。
        var tempPath = iniPath + "." + Guid.NewGuid().ToString("N") + TemporaryFileSuffix;
        string backupPath;
        try
        {
            backupPath = NextBackupPath(iniPath, _clock());
            _fileSystem.WriteAllText(tempPath, text);
            _fileSystem.Replace(tempPath, iniPath, backupPath);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or ArgumentException
                                       or NotSupportedException)
        {
            TryDeleteTemporaryFile(tempPath);
            return Failed(
                $"写入未完成（{ex.GetType().Name}）：原 ini 未被改动，临时文件已清理",
                directory,
                iniPath,
                personalMatches,
                stopwatch.Elapsed);
        }

        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"配置合成完成：白名单命中 {personalMatches} 个键（取本机值），共享层覆盖 {merged.KeysFromShared} 个非白名单键，补齐 {merged.KeysAdded} 个键，丢弃本机独有非白名单键 {merged.KeysDropped} 个；备份 {Path.GetFileName(backupPath)}");

        if (!directory.FromRegistry)
        {
            message += $"；{N1mmUserDirectoryLocator.RunOnceHint}";
        }

        Log(message);

        return new ConfigSynthesisOutcome(
            ConfigSynthesisStatus.Succeeded,
            ConfigSynthesisReason.Succeeded,
            message,
            directory.DirectoryPath,
            directory.FromRegistry,
            iniPath,
            backupPath,
            personalMatches,
            merged.AddedSections,
            merged.KeysFromLocal,
            merged.KeysFromShared,
            merged.KeysAdded,
            merged.KeysDropped,
            stopwatch.Elapsed);
    }

    /// <summary>本机 ini 探测顺序（Lead 裁定：带空格的真机文件名优先）。</summary>
    private string? FindLocalIni(string directoryPath)
    {
        foreach (var fileName in new[] { SpacedIniFileName, DefaultIniFileName })
        {
            var candidate = Path.Combine(directoryPath, fileName);
            if (_fileSystem.FileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 备份名 = <c>&lt;实际命中的本机文件名&gt;.bak-&lt;yyyyMMddHHmmss&gt;</c>；
    /// 已存在则顺延 <c>-2</c>、<c>-3</c>…（<see cref="IConfigFileSystem.Replace"/> 要求备份路径不存在，
    /// 物理实现对重名**响亮失败**，绝不覆盖既有备份）。
    /// </summary>
    private string NextBackupPath(string iniPath, DateTime timestamp)
    {
        var stamp = timestamp.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var basePath = iniPath + BackupInfix + stamp;

        if (!_fileSystem.FileExists(basePath))
        {
            return basePath;
        }

        for (var attempt = 2; attempt <= MaxBackupAttempts; attempt++)
        {
            var candidate = basePath + "-" + attempt.ToString(CultureInfo.InvariantCulture);
            if (!_fileSystem.FileExists(candidate))
            {
                return candidate;
            }
        }

        throw new IOException("备份文件重名过多，已放弃写入");
    }

    private static int CountPersonalKeys(IniDocument document)
        => document.Lines.Count(line =>
            line.Kind == IniLineKind.KeyValue
            && line.Section is not null
            && line.Key is not null
            && N1mmIniWhitelist.IsPersonal(line.Section, line.Key));

    /// <summary>
    /// 合成的核心（纯内存，三趟）：
    /// 第 0 趟建共享层索引（**凭据永不入索引**）；第 1 趟以本机行序为骨架替换/丢弃；
    /// 第 2 趟把共享层缺的键补进对应段尾、缺的段按共享层顺序追加到文件末尾。
    /// </summary>
    private static MergeResult Merge(IniDocument local, IniDocument shared)
    {
        var sharedIndex = new Dictionary<(string Section, string Key), IniLine>(PairComparer.Instance);
        var sharedBySection = new Dictionary<string, List<IniLine>>(StringComparer.OrdinalIgnoreCase);
        var sharedSectionOrder = new List<string>();

        // 第 0 趟：共享层索引（同段同键取首次出现；凭据类键根本不进索引）
        foreach (var line in shared.Lines)
        {
            if (line.Kind != IniLineKind.KeyValue || line.Section is null || line.Key is null)
            {
                continue;
            }

            if (N1mmIniWhitelist.IsCredential(line.Section, line.Key))
            {
                // 凭据纪律：共享层里的比赛上报密码永不写进结果
                continue;
            }

            if (!sharedIndex.TryAdd((line.Section, line.Key), line))
            {
                continue;
            }

            if (!sharedBySection.TryGetValue(line.Section, out var sectionLines))
            {
                sectionLines = [];
                sharedBySection[line.Section] = sectionLines;
                sharedSectionOrder.Add(line.Section);
            }

            sectionLines.Add(line);
        }

        // 第 1 趟：本机行序为骨架
        var output = new List<IniLine>(local.Lines.Count);
        var consumed = new HashSet<(string Section, string Key)>(PairComparer.Instance);
        var keysFromLocal = 0;
        var keysFromShared = 0;
        var keysDropped = 0;

        foreach (var line in local.Lines)
        {
            if (line.Kind != IniLineKind.KeyValue || line.Section is null || line.Key is null)
            {
                // 空行 / 注释 / 段头 / 无法识别的行：原样保留（保序、保注释、保空行）
                output.Add(line);
                continue;
            }

            if (N1mmIniWhitelist.IsPersonal(line.Section, line.Key))
            {
                // AC1：白名单（含凭据）取本机值，原文逐字节保留
                output.Add(line);
                keysFromLocal++;
                consumed.Add((line.Section, line.Key));
                continue;
            }

            if (sharedIndex.TryGetValue((line.Section, line.Key), out var sharedLine))
            {
                // AC2：非白名单键只取共享层值
                output.Add(sharedLine);
                keysFromShared++;
                consumed.Add((line.Section, line.Key));
                continue;
            }

            // AC2：本机独有的非白名单键丢弃（白名单是穷举的，否则隔离失效）
            keysDropped++;
        }

        // 第 2 趟：共享层补齐（段内插到段尾；新段按共享层顺序追加）
        var addedSections = new List<string>();
        var keysAdded = 0;

        foreach (var sectionName in sharedSectionOrder)
        {
            var missing = sharedBySection[sectionName]
                .Where(line => !consumed.Contains((line.Section!, line.Key!)))
                .ToList();

            if (missing.Count == 0)
            {
                continue;
            }

            if (HasSection(output, sectionName))
            {
                output.InsertRange(FindSectionEnd(output, sectionName), missing);
            }
            else
            {
                if (output.Count > 0 && output[^1].Kind != IniLineKind.Blank)
                {
                    output.Add(new IniLine(IniLineKind.Blank, string.Empty, null, null, null));
                }

                output.Add(new IniLine(IniLineKind.SectionHeader, "[" + sectionName + "]", sectionName, null, null));
                output.AddRange(missing);
                addedSections.Add(sectionName);
            }

            keysAdded += missing.Count;
        }

        return new MergeResult(output, keysFromLocal, keysFromShared, keysAdded, keysDropped, addedSections);
    }

    private static bool HasSection(IReadOnlyList<IniLine> lines, string sectionName)
        => lines.Any(line =>
            line.Kind == IniLineKind.SectionHeader
            && line.Section is not null
            && string.Equals(line.Section, sectionName, StringComparison.OrdinalIgnoreCase));

    /// <summary>段末尾的插入位：该段最后一个非空行之后（段尾空行仍留在新增键之前）。</summary>
    private static int FindSectionEnd(IReadOnlyList<IniLine> lines, string sectionName)
    {
        var start = -1;
        for (var index = 0; index < lines.Count; index++)
        {
            if (lines[index].Kind == IniLineKind.SectionHeader
                && lines[index].Section is not null
                && string.Equals(lines[index].Section, sectionName, StringComparison.OrdinalIgnoreCase))
            {
                start = index;
                break;
            }
        }

        if (start < 0)
        {
            return lines.Count;
        }

        var end = lines.Count;
        for (var index = start + 1; index < lines.Count; index++)
        {
            if (lines[index].Kind == IniLineKind.SectionHeader)
            {
                end = index;
                break;
            }
        }

        var insertAt = end;
        while (insertAt > start + 1 && lines[insertAt - 1].Kind == IniLineKind.Blank)
        {
            insertAt--;
        }

        return insertAt;
    }

    private TextReadResult TryReadText(string path)
    {
        try
        {
            return new TextReadResult(_fileSystem.ReadAllText(path), null, IsEncodingFailure: false);
        }
        catch (DecoderFallbackException)
        {
            return new TextReadResult(null, "DecoderFallbackException", IsEncodingFailure: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new TextReadResult(null, ex.GetType().Name, IsEncodingFailure: false);
        }
    }

    private void TryDeleteTemporaryFile(string path)
    {
        try
        {
            _fileSystem.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"临时文件清理失败（{ex.GetType().Name}）");
        }
    }

    private void Log(string message) => _log?.Invoke(message);

    private static ConfigSynthesisOutcome Refused(
        ConfigSynthesisReason reason,
        string message,
        N1mmUserDirectory directory,
        string? iniPath,
        int personalMatches,
        TimeSpan elapsed)
        => new(
            ConfigSynthesisStatus.Refused,
            reason,
            message,
            directory.DirectoryPath,
            directory.FromRegistry,
            iniPath,
            BackupPath: null,
            personalMatches,
            Array.Empty<string>(),
            0,
            0,
            0,
            0,
            elapsed);

    private static ConfigSynthesisOutcome Failed(
        string message,
        N1mmUserDirectory directory,
        string iniPath,
        int personalMatches,
        TimeSpan elapsed)
        => new(
            ConfigSynthesisStatus.Failed,
            ConfigSynthesisReason.WriteFailed,
            message,
            directory.DirectoryPath,
            directory.FromRegistry,
            iniPath,
            BackupPath: null,
            personalMatches,
            Array.Empty<string>(),
            0,
            0,
            0,
            0,
            elapsed);

    /// <summary>一段文本读出来的结局（区分"读不到"与"不是 UTF-8"）。</summary>
    private sealed record TextReadResult(string? Text, string? FailureName, bool IsEncodingFailure);

    /// <summary>合成结果 + 各项计数（只含计数，不含键值）。</summary>
    private sealed record MergeResult(
        List<IniLine> Lines,
        int KeysFromLocal,
        int KeysFromShared,
        int KeysAdded,
        int KeysDropped,
        IReadOnlyList<string> AddedSections);

    /// <summary>段名/键名的比较器：忽略大小写（对齐 Windows INI API 语义）。</summary>
    private sealed class PairComparer : IEqualityComparer<(string Section, string Key)>
    {
        public static readonly PairComparer Instance = new();

        public bool Equals((string Section, string Key) x, (string Section, string Key) y)
            => string.Equals(x.Section, y.Section, StringComparison.OrdinalIgnoreCase)
               && string.Equals(x.Key, y.Key, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Section, string Key) obj)
            => HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Section),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Key));
    }
}
