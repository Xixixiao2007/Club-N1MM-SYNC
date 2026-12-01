using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ClubN1MM.Client.Config;

/// <summary>
/// 共享层导出的编排层（C13）：<b>本机 ini → 一份可以传出去的共享层 ini</b>。
///
/// <para>本票治的病：T5 只保证"密码不传播、不记录"，<b>不保证共享层文件本身干净</b> ——
/// 管理员导出时，本机 ini 里的 <c>[Other] Score Reporting Password</c> 与全部个人键
/// （呼号/串口/音频/窗口几何/IsOpen）都可能被写进要上传的共享层，然后合法地分发给全体成员。
/// 这里让"传出去的那份"天然干净。</para>
///
/// <para><b>三条硬口径</b>：</para>
/// <list type="number">
///   <item><b>剥离判据唯一</b>：只问 <see cref="N1mmIniWhitelist.IsPersonal"/> 与
///         <see cref="N1mmIniWhitelist.IsCredential"/>。<b>不另写第二份黑名单</b> ——
///         白名单将来改了，导出自动跟随（AC2）。</item>
///   <item><b>保留内容逐字节不变</b>：段序/键序/注释/空行/<c>=</c> 两侧空格全靠
///         <see cref="IniDocument"/> 的行模型原样搬运，绝不重新格式化（AC4）。</item>
///   <item><b>不覆盖任何既有文件</b>：输出已存在就响亮拒绝；落地走"同目录临时文件 + 原子改名"（AC6）。</item>
/// </list>
/// </summary>
public sealed class SharedLayerExporter
{
    /// <summary>临时文件后缀；实际名字是 <c>&lt;out&gt;.&lt;guid&gt;.exporting</c>
    /// （同目录 = 同卷 = 原子改名；每次唯一 = 两个实例不会写同一个临时文件）。</summary>
    public const string TemporaryFileSuffix = ".exporting";

    private readonly IConfigFileSystem _fileSystem;
    private readonly Action<string>? _log;

    /// <param name="fileSystem">文件读写边界（<b>唯一碰磁盘的地方</b>，失败注入点）。</param>
    /// <param name="log">诊断日志（只写路径/段名/计数，<b>绝不写键值</b>）。</param>
    public SharedLayerExporter(IConfigFileSystem fileSystem, Action<string>? log = null)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _log = log;
    }

    /// <summary>
    /// 把 <paramref name="localIniPath"/>（本机 ini）导出成 <paramref name="outputIniPath"/>（共享层）。
    ///
    /// <para>永不抛"业务失败"式异常：一律返回 <see cref="SharedLayerExportResult"/>。
    /// 拒绝/失败时输出文件不会被创建、既有文件一个字节都不会变。</para>
    /// </summary>
    public SharedLayerExportResult Export(string localIniPath, string outputIniPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localIniPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputIniPath);

        var stopwatch = Stopwatch.StartNew();

        // ① 源可读性：先判输入（读不成就不必谈输出）
        if (!_fileSystem.FileExists(localIniPath))
        {
            return Refused(
                SharedLayerExportReason.SourceMissing,
                $"本机 ini 不存在（{localIniPath}）：拒绝导出，未写出任何文件",
                localIniPath,
                outputIniPath,
                stopwatch.Elapsed);
        }

        var read = TryReadText(localIniPath);
        if (read.Text is null)
        {
            return Refused(
                SharedLayerExportReason.SourceUnreadable,
                read.IsEncodingFailure
                    ? $"本机 ini 不是合法的 UTF-8 文本（{localIniPath}）：拒绝导出，以免写出乱码"
                    : $"本机 ini 无法读取（{localIniPath}，{read.FailureName}）：未写出任何文件",
                localIniPath,
                outputIniPath,
                stopwatch.Elapsed);
        }

        // ② 纯内存剥离（AC2 / AC4 / AC5）：不碰磁盘
        var document = IniDocument.Parse(read.Text);
        var strip = Strip(document);

        // ③ AC6：输出已存在 → 响亮拒绝。**绝不覆盖既有文件、绝不删除**
        //    （重名要响亮，与备份纪律同一条）。
        if (_fileSystem.FileExists(outputIniPath))
        {
            return new SharedLayerExportResult(
                SharedLayerExportStatus.RefusedOutputExists,
                SharedLayerExportReason.OutputAlreadyExists,
                $"输出文件已存在（{outputIniPath}）：拒绝覆盖，既有文件未被改动；请换一个输出路径或先自行移走它",
                localIniPath,
                outputIniPath,
                strip.KeptKeys,
                strip.StrippedKeys,
                strip.RemovedSections,
                stopwatch.Elapsed);
        }

        // ④ 落地：同目录临时文件 → 原子改名。目标不存在，所以这次改名是"新建"。
        var text = IniDocument.Join(strip.Lines, document.NewLine, document.EndsWithNewLine);
        var tempPath = outputIniPath + "." + Guid.NewGuid().ToString("N") + TemporaryFileSuffix;

        try
        {
            _fileSystem.WriteAllText(tempPath, text);
            _fileSystem.Replace(tempPath, outputIniPath, backupPath: null);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or ArgumentException
                                       or NotSupportedException)
        {
            TryDeleteTemporaryFile(tempPath);
            return new SharedLayerExportResult(
                SharedLayerExportStatus.FailedWrite,
                SharedLayerExportReason.WriteFailed,
                $"写入未完成（{ex.GetType().Name}）：输出文件未生成，临时文件已清理",
                localIniPath,
                outputIniPath,
                strip.KeptKeys,
                strip.StrippedKeys,
                strip.RemovedSections,
                stopwatch.Elapsed);
        }

        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"共享层导出完成：保留 {strip.KeptKeys} 个键，剥离 {strip.StrippedKeys} 个个人/凭据键，删除 {strip.RemovedSections.Count} 个空段头；输出 {outputIniPath}");

        Log(message);

        return new SharedLayerExportResult(
            SharedLayerExportStatus.Exported,
            SharedLayerExportReason.Exported,
            message,
            localIniPath,
            outputIniPath,
            strip.KeptKeys,
            strip.StrippedKeys,
            strip.RemovedSections,
            stopwatch.Elapsed);
    }

    /// <summary>
    /// 剥离的核心（纯内存，两趟）：
    /// 第 1 趟按段名（忽略大小写）数"该段有几个键、其中几个要被剥离"；
    /// 第 2 趟出队 —— 键值行按判据取舍，段头在"段内有键且全被剥离"时一并丢弃（AC5），
    /// 其余行（注释/空行/无法识别的行）<b>原样保留</b>（AC4）。
    /// </summary>
    private static StripResult Strip(IniDocument document)
    {
        var sectionCounts = new Dictionary<string, SectionKeyCount>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in document.Lines)
        {
            if (line.Kind != IniLineKind.KeyValue || line.Section is null || line.Key is null)
            {
                continue;
            }

            if (!sectionCounts.TryGetValue(line.Section, out var counts))
            {
                counts = new SectionKeyCount();
                sectionCounts[line.Section] = counts;
            }

            counts.Total++;
            if (IsStripTarget(line.Section, line.Key))
            {
                counts.Stripped++;
            }
        }

        var output = new List<IniLine>(document.Lines.Count);
        var removedSections = new List<string>();
        var keptKeys = 0;
        var strippedKeys = 0;

        foreach (var line in document.Lines)
        {
            switch (line.Kind)
            {
                case IniLineKind.KeyValue when line.Section is not null && line.Key is not null:
                    if (IsStripTarget(line.Section, line.Key))
                    {
                        strippedKeys++;
                    }
                    else
                    {
                        output.Add(line);
                        keptKeys++;
                    }

                    break;

                case IniLineKind.SectionHeader:
                    if (line.Section is not null
                        && sectionCounts.TryGetValue(line.Section, out var counts)
                        && counts.Total > 0
                        && counts.Stripped == counts.Total)
                    {
                        // AC5：段内键全被剥离 → 段头一并删除，不留空段
                        removedSections.Add(line.Section);
                    }
                    else
                    {
                        output.Add(line);
                    }

                    break;

                default:
                    // 空行 / 注释 / 垃圾行：都是"未被剥离的内容"，原样保留（AC4）。
                    // 段头之前就出现 `=` 的行（Section 为 null，问不了白名单）也走这里 ——
                    // 它是一条**保留的键值行**，不计它会让 KEPT+STRIPPED 与源键数对不上，
                    // "计数自洽"就成了假的（审查 NOTE-3）。
                    output.Add(line);
                    if (line.Kind == IniLineKind.KeyValue)
                    {
                        keptKeys++;
                    }

                    break;
            }
        }

        return new StripResult(output, keptKeys, strippedKeys, removedSections);
    }

    /// <summary>
    /// 剥离判据 —— <b>唯一来源就是白名单</b>（AC2）。凭据本来也被
    /// <see cref="N1mmIniWhitelist.IsPersonal"/> 命中，这里仍显式并列 <c>IsCredential</c>：
    /// 万一将来有哪条凭据规则不再同时是"个人层"，也不会有第二个答案。
    /// </summary>
    private static bool IsStripTarget(string section, string key)
        => N1mmIniWhitelist.IsPersonal(section, key) || N1mmIniWhitelist.IsCredential(section, key);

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

    private static SharedLayerExportResult Refused(
        SharedLayerExportReason reason,
        string message,
        string localIniPath,
        string outputIniPath,
        TimeSpan elapsed)
        => new(
            SharedLayerExportStatus.RefusedNotReadable,
            reason,
            message,
            localIniPath,
            outputIniPath,
            KeptKeys: 0,
            StrippedKeys: 0,
            RemovedSections: [],
            elapsed);

    /// <summary>一段文本读出来的结局（区分"读不到"与"不是 UTF-8"）。</summary>
    private sealed record TextReadResult(string? Text, string? FailureName, bool IsEncodingFailure);

    /// <summary>某段的键计数（只数不存键名，内存里不留键值）。</summary>
    private sealed class SectionKeyCount
    {
        public int Total { get; set; }

        public int Stripped { get; set; }
    }

    /// <summary>剥离结果：出队的行 + 计数 + 被删掉的段头名。</summary>
    private sealed record StripResult(
        List<IniLine> Lines,
        int KeptKeys,
        int StrippedKeys,
        IReadOnlyList<string> RemovedSections);
}
