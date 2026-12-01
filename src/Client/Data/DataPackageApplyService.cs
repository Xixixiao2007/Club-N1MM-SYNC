using System.Diagnostics;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Config;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Storage;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Data;

/// <summary>
/// 数据包"真正落地"的编排层（C12 / D17）。
///
/// <para>在它之前，服务端能抓取并按版本下发数据，但 <c>src/Client/**</c> 对数据包<b>零引用</b> ——
/// "两份会丢分的数据自动保持最新"在成员机上等于不存在。</para>
///
/// <para><b>顺序即纪律</b>：UserDir 判定排在拉清单之前（没装 N1MM 就不发任何 HTTP）。</para>
///
/// <para><b>两阶段</b>（票内「实施口径」补充节第 3 条）：先把清单里的每个文件都下到暂存位并校验，
/// 全部通过了才开始备份+替换 —— 于是任何下载/校验失败都不会动到落点文件（AC4），
/// 而暂存位与落点同目录（同卷才谈得上原子改名，AC6）。</para>
///
/// <para><b>同一落点只落一次</b>（D5）：清单里出现仅大小写不同的两条时，按<b>落点路径</b>去重并保留第一条；
/// sha 不同则整包拒绝 —— 否则两条会抢同一个备份名，变成"文件已更新、却报 FailedWrite"的假失败。</para>
///
/// <para>永不抛"应用失败"式异常（调用方主动取消除外）：一律返回 <see cref="DataPackageApplyOutcome"/>。</para>
/// </summary>
public sealed class DataPackageApplyService
{
    /// <summary>暂存文件后缀：<c>&lt;落点&gt;.&lt;guid&gt;.staged</c>，与落点同目录。</summary>
    public const string StagedFileSuffix = ".staged";

    /// <summary>备份名中缀：<c>&lt;文件名&gt;.bak-&lt;yyyyMMddHHmmss&gt;</c>（AC5）。</summary>
    /// <remarks>C20 / D3：命名的**唯一**出处在 <see cref="AtomicReplace.BackupName"/>；这里是转发常量，
    /// 只为不打断既有调用方/测试（字面量再写一遍就等于又开了一处命名）。</remarks>
    public const string BackupInfix = AtomicReplace.BackupInfix;

    private readonly ApiClient _api;
    private readonly IN1mmUserDirectoryLocator _userDirectoryLocator;
    private readonly IDataFileSystem _fileSystem;
    private readonly Func<DateTime> _clock;
    private readonly Action<string>? _log;

    /// <param name="api">下载通道（本票新增 <see cref="ApiClient.GetDataPackageFilesAsync"/> 与
    /// <see cref="ApiClient.DownloadPackageFileAsync"/>）。</param>
    /// <param name="userDirectoryLocator">UserDir 定位（测试注入，绝不读真注册表）。</param>
    /// <param name="fileSystem">文件边界（AC6 的失败注入点）。</param>
    /// <param name="clock">备份时间戳用的时钟；省略即本机当前时间（测试注入固定值）。</param>
    /// <param name="log">诊断日志（只写路径/文件名，不写任何配置值）。</param>
    public DataPackageApplyService(
        ApiClient api,
        IN1mmUserDirectoryLocator userDirectoryLocator,
        IDataFileSystem fileSystem,
        Func<DateTime>? clock = null,
        Action<string>? log = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _userDirectoryLocator = userDirectoryLocator ?? throw new ArgumentNullException(nameof(userDirectoryLocator));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _clock = clock ?? (() => DateTime.Now);
        _log = log;
    }

    /// <summary>
    /// 让服务器当前的数据包在本机生效：拉清单 → 白名单/形状校验 → 全部下载+校验 → 逐个备份+替换。
    ///
    /// <para>用 <c>selected.PackageId</c> 定位包、<c>selected.Version</c> 只用于消息；<b>成员清单取自
    /// <c>/files</c> 端点而不是 <c>selected.Files</c></b> —— 一次操作的权威来源是它自己那次请求，
    /// 而不是调用方手里可能过期的状态快照。</para>
    /// </summary>
    public async Task<DataPackageApplyOutcome> ApplyAsync(DataPackageRef selected, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selected);
        var stopwatch = Stopwatch.StartNew();

        // ① 没有 UserDir（没装 / 从没运行过）→ 拒绝。排在拉清单之前，所以连一个 HTTP 都不会发。
        var directory = _userDirectoryLocator.Resolve();
        if (!Directory.Exists(directory.DirectoryPath))
        {
            return Outcome(
                DataPackageApplyStatus.RefusedNotInstalled,
                $"{N1mmUserDirectoryLocator.RunOnceHint}（{directory.DirectoryPath} 不存在）：未拉清单、未改动任何文件",
                selected, directory.DirectoryPath, [], stopwatch.Elapsed);
        }

        // ② 清单：唯一权威来源
        IReadOnlyList<PackageFileInfo> manifest;
        try
        {
            manifest = await _api.GetDataPackageFilesAsync(selected.PackageId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiException ex)
        {
            return Outcome(
                DataPackageApplyStatus.FailedDownload,
                $"数据包 {selected.Version} 的成员清单拉取失败：{ex.Message}；未改动任何文件",
                selected, directory.DirectoryPath, [], stopwatch.Elapsed);
        }

        // ③ 白名单 + 形状：整包先过一遍，任何一个不合规就**一个成员都不下**（AC3 是安全边界）
        var plan = new List<(PackageFileInfo Entry, N1mmDataFile File)>();
        foreach (var entry in manifest)
        {
            if (!N1mmDataFileLanding.TryResolve(entry.Filename, out var file))
            {
                return Outcome(
                    DataPackageApplyStatus.RefusedUnknownFile,
                    $"数据包 {selected.Version} 含未知数据文件：{entry.Filename}；"
                    + "白名单只有 wl_cty.dat 与 MASTER.SCP，整包拒绝（未下载任何成员、未改动任何文件）",
                    selected, directory.DirectoryPath, [], stopwatch.Elapsed);
            }

            if (!Sha256Hex.IsWellFormed(entry.Sha256))
            {
                return Outcome(
                    DataPackageApplyStatus.FailedChecksum,
                    $"数据包 {selected.Version} 的成员 {entry.Filename} 的 sha256 不是 64 位十六进制："
                    + $"{entry.Sha256 ?? "<null>"}；拒绝下载（未改动任何文件）",
                    selected, directory.DirectoryPath, [], stopwatch.Elapsed);
            }

            plan.Add((entry, file));
        }

        if (plan.Count == 0)
        {
            // 数据包却零成员 = 服务端登记不一致（C1 残留风险 2）。什么都不做：不建目录、不动盘。
            // 结局**不是** Applied（C17 / D23）：IsApplied 的语义是"本机已与该包一致"，而这里磁盘一个字节
            // 都没写 —— 报 Applied 会让 UI / --check 显示"已是最新"。也**不是** FailedDownload：
            // 清单与下载都没失败，"失败"的是包里没有成员这件事。
            return Outcome(
                DataPackageApplyStatus.RefusedEmptyPackage,
                $"数据包 {selected.Version} 的成员清单为空：没有文件需要落地，未建目录、未改动任何文件"
                + "（本次未写入任何字节，不算已应用）",
                selected, directory.DirectoryPath, [], stopwatch.Elapsed);
        }

        // ③.5 同一落点的重复成员（D5）：按**落点路径**大小写不敏感去重，保留清单里第一条（结局与消息可复现）。
        //
        // 为什么必须去重：白名单按 OrdinalIgnoreCase 接受 `MASTER.SCP`，所以清单里再来一条 `master.scp` 也合法，
        // 两条解析到同一个 landingPath；阶段 ⑥ 又用同一个 stamp → 第二个 backupPath 与第一个相同 →
        // File.Copy 撞名 → "文件其实已更新、却报 FailedWrite" 的确定性假失败。
        //
        // 两种重复的处理不同：sha 相同 = 同一份字节 → 只落一次；sha 不同 = 清单自相矛盾（不知道该以哪份为准）
        // → 整包拒绝。拒绝点排在这里是有意的：此时连落点目录都还没建（④ 在它之后），所以是真正的"不写盘"。
        var dedupedPlan = new List<(PackageFileInfo Entry, N1mmDataFile File)>(plan.Count);
        var firstByTargetPath = new Dictionary<string, PackageFileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var (entry, file) in plan)
        {
            var targetPath = N1mmDataFileLanding.PathFor(directory.DirectoryPath, file);
            if (!firstByTargetPath.TryGetValue(targetPath, out var first))
            {
                firstByTargetPath.Add(targetPath, entry);
                dedupedPlan.Add((entry, file));
                continue;
            }

            if (Sha256Hex.Matches(first.Sha256, entry.Sha256))
            {
                continue;
            }

            return Outcome(
                DataPackageApplyStatus.FailedDownload,
                $"数据包 {selected.Version} 的清单自相矛盾：{first.Filename} 与 {entry.Filename} 落在同一个落点"
                + $"（{Path.GetFileName(targetPath)}）却声明了不同的 sha256；"
                + "整包拒绝（未下载任何成员、未建目录、未改动任何文件）",
                selected, directory.DirectoryPath, [], stopwatch.Elapsed);
        }

        var skippedByDedupe = plan.Count - dedupedPlan.Count;
        plan = dedupedPlan;

        // ④ 落点目录（白名单里的文件同属 SupportFiles；"所有条目同目录"这个不变量由 AC3 用例钉住）
        var supportFiles = N1mmDataFileLanding.FolderPathFor(directory.DirectoryPath, plan[0].File);
        try
        {
            _fileSystem.EnsureDirectory(supportFiles);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Outcome(
                DataPackageApplyStatus.FailedWrite,
                $"落点目录无法创建（{ex.GetType().Name}）：{supportFiles}：{ex.Message}；未改动任何文件",
                selected, directory.DirectoryPath, [], stopwatch.Elapsed);
        }

        // ⑤ 阶段 A：把每个成员都下到暂存位并校验 —— 这一阶段**不碰落点文件**
        var staging = new List<Staging>();
        var stagingPaths = new List<string>();
        try
        {
            foreach (var (entry, file) in plan)
            {
                // 落点名以磁盘既有拼写为准：照服务端拼写写盘会把 master.scp 改名成 MASTER.SCP
                // （本机探针实测，见 .scratch/evidence/C12-landing-probe.log §4）
                var landingPath = _fileSystem.ResolveExistingPath(supportFiles, file.LandingFilename)
                                  ?? N1mmDataFileLanding.PathFor(directory.DirectoryPath, file);
                var stagingPath = landingPath + "." + Guid.NewGuid().ToString("N") + StagedFileSuffix;
                stagingPaths.Add(stagingPath);

                await _api.DownloadPackageFileAsync(selected.PackageId, entry.Sha256, stagingPath, cancellationToken)
                    .ConfigureAwait(false);

                staging.Add(new Staging(entry, file, landingPath, stagingPath));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            CleanupStaged(stagingPaths);
            throw;
        }
        catch (DataPackageChecksumException ex)
        {
            CleanupStaged(stagingPaths);
            return Outcome(
                DataPackageApplyStatus.FailedChecksum,
                $"数据包 {selected.Version} 的成员校验失败：{ex.Message}；已丢弃暂存文件，落点文件一字未动",
                selected, directory.DirectoryPath, [], stopwatch.Elapsed);
        }
        catch (ApiException ex)
        {
            CleanupStaged(stagingPaths);
            return Outcome(
                DataPackageApplyStatus.FailedDownload,
                $"数据包 {selected.Version} 下载失败：{ex.Message}；已丢弃暂存文件，落点文件一字未动",
                selected, directory.DirectoryPath, [], stopwatch.Elapsed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
        {
            // 本地写不进暂存位 / 正文传到一半断了：两者都属"没把字节弄到本地"，不猜是哪一种
            CleanupStaged(stagingPaths);
            return Outcome(
                DataPackageApplyStatus.FailedDownload,
                $"数据包 {selected.Version} 未能落到本地（{ex.GetType().Name}）：{ex.Message}；落点文件一字未动",
                selected, directory.DirectoryPath, [], stopwatch.Elapsed);
        }

        // ⑥ 阶段 B：逐个备份 + 同卷原子替换
        var landedAt = _clock();
        var results = new List<DataFileApplyResult>(staging.Count);
        foreach (var item in staging)
        {
            // 旧文件存在才备份（首次落地没有"旧内容"可备）
            string? backupPath = null;
            try
            {
                // C20 / D3 + D21 口径：备份名与替换机制都来自 Storage.AtomicReplace 那一处。
                // 解析**必须留在 try 内**：数据落地的策略是重名响亮失败（BackupCollision.Fail），
                // 它在这里抛 IOException —— 放到 try 外就会直接穿出 ApplyAsync（正是本票 D6 那类病）。
                if (_fileSystem.FileExists(item.LandingPath))
                {
                    backupPath = AtomicReplace.ResolveBackupPath(
                        item.LandingPath, landedAt, BackupCollision.Fail, _fileSystem.FileExists);
                }

                _fileSystem.Replace(item.StagingPath, item.LandingPath, backupPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 备份重名（AC5 要求响亮失败、绝不覆盖既有备份）与磁盘/权限失败都落在这里
                CleanupStaged(stagingPaths);
                results.Add(new DataFileApplyResult(
                    item.Entry.Filename,
                    DataPackageApplyStatus.FailedWrite,
                    $"{item.File.LandingFilename} 未替换：{ex.Message}",
                    item.LandingPath,
                    backupPath is not null && _fileSystem.FileExists(backupPath) ? backupPath : null));

                return Outcome(
                    DataPackageApplyStatus.FailedWrite,
                    $"数据包 {selected.Version} 落地失败（{item.File.LandingFilename}）：{ex.Message}；"
                    + $"已生效 {results.Count(r => r.Status == DataPackageApplyStatus.Applied)}/{staging.Count} 个文件，"
                    + "其余落点保持原样，暂存文件已清理",
                    selected, directory.DirectoryPath, results, stopwatch.Elapsed);
            }

            results.Add(new DataFileApplyResult(
                item.Entry.Filename,
                DataPackageApplyStatus.Applied,
                $"{item.File.LandingFilename} 已更新" + (backupPath is null ? string.Empty : "，旧文件已备份"),
                item.LandingPath,
                backupPath));
        }

        var backups = results.Count(r => r.BackupPath is not null);
        // 被去重跳过的条数要写进消息：否则运维看到"清单 3 条、结果 2 个文件"时没有任何线索（静默丢弃）。
        var message = $"数据包 {selected.Version} 已落地：{string.Join("、", results.Select(r => Path.GetFileName(r.LandingPath)))}"
                      + $"（备份 {backups} 份"
                      + (skippedByDedupe == 0 ? string.Empty : $"，跳过 {skippedByDedupe} 条重复成员")
                      + "）";
        Log(message);
        return Outcome(DataPackageApplyStatus.Applied, message, selected, directory.DirectoryPath, results, stopwatch.Elapsed);
    }

    private void CleanupStaged(IEnumerable<string> stagingPaths)
    {
        foreach (var path in stagingPaths)
        {
            try
            {
                _fileSystem.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 清理尽力而为：失败也不能掩盖原始结局
                Log($"清理暂存文件失败（{ex.GetType().Name}）：{path}");
            }
        }
    }

    private static DataPackageApplyOutcome Outcome(
        DataPackageApplyStatus status,
        string message,
        DataPackageRef selected,
        string userDirectory,
        IReadOnlyList<DataFileApplyResult> files,
        TimeSpan elapsed)
        => new(status, message, selected.PackageId, selected.Version, userDirectory, files, elapsed);

    private void Log(string message) => _log?.Invoke(message);

    /// <summary>一个"已下到暂存位、等待替换"的成员。</summary>
    private sealed record Staging(PackageFileInfo Entry, N1mmDataFile File, string LandingPath, string StagingPath);
}
