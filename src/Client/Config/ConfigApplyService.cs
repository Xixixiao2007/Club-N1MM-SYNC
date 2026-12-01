using System.Diagnostics;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Installer;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Config;

/// <summary>
/// 配置包"落地并生效"的编排层（C11 / D6 / D7）。
///
/// <para>它把三段已有能力接成一条线：<b>下载（ApiClient）→ 校验（sha256）→ 合成（ConfigSynthesisService）</b>。
/// 在它之前，合成器在生产代码里零调用方 —— D6/D7 承诺的"客户端可切换配置且不丢个人项"在成员机上等于不存在。</para>
///
/// <para><b>顺序即纪律</b>：<c>无 UserDir</c> 与 <c>N1MM 运行中</c> 两项判定都排在**下载之前**，
/// 所以被拒绝时不仅本机 ini 没动，连缓存目录都不会被写（AC4 的"不得先写盘再判定"）。</para>
/// </summary>
public sealed class ConfigApplyService
{
    /// <summary>缓存子目录名：<c>%LOCALAPPDATA%\ClubN1MM\cache\config</c>（与安装链缓存同根不同子目录）。</summary>
    public const string CacheFolderName = "config";

    /// <summary>缓存文件后缀。内容寻址的文件名是 <c>&lt;sha256&gt;.ini</c>。</summary>
    public const string CacheFileExtension = ".ini";

    private readonly ApiClient _api;
    private readonly ConfigSynthesisService _synthesizer;
    private readonly IN1mmProcessChecker _processChecker;
    private readonly IN1mmUserDirectoryLocator _userDirectoryLocator;
    private readonly string _cacheRoot;
    private readonly Action<string>? _log;

    /// <param name="api">下载通道（本票新增 <c>DownloadConfigPackageAsync</c>）。</param>
    /// <param name="synthesizer">T5 的合成器；本票不改它的语义，只负责调用。</param>
    /// <param name="processChecker">下载前的 N1MM 运行中判定（与合成器同源，不复用实现但同语义）。</param>
    /// <param name="userDirectoryLocator">UserDir 定位（测试注入，绝不读真注册表）。</param>
    /// <param name="cacheRoot">配置文件缓存目录；省略即 <see cref="DefaultCacheRoot"/>。</param>
    /// <param name="log">诊断日志（只写路径/计数，不写键值）。</param>
    public ConfigApplyService(
        ApiClient api,
        ConfigSynthesisService synthesizer,
        IN1mmProcessChecker processChecker,
        IN1mmUserDirectoryLocator userDirectoryLocator,
        string? cacheRoot = null,
        Action<string>? log = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _synthesizer = synthesizer ?? throw new ArgumentNullException(nameof(synthesizer));
        _processChecker = processChecker ?? throw new ArgumentNullException(nameof(processChecker));
        _userDirectoryLocator = userDirectoryLocator ?? throw new ArgumentNullException(nameof(userDirectoryLocator));
        _cacheRoot = string.IsNullOrWhiteSpace(cacheRoot) ? DefaultCacheRoot : cacheRoot;
        _log = log;
    }

    /// <summary>默认缓存目录：<c>%LOCALAPPDATA%\ClubN1MM\cache\config</c>。</summary>
    public static string DefaultCacheRoot => Path.Combine(InstallerCache.DefaultRoot, CacheFolderName);

    /// <summary>某个 sha256 的缓存文件路径（形状不合法即抛，绝不拼出去一个目录外的路径）。</summary>
    public string PathForSha256(string sha256)
        => Path.Combine(_cacheRoot, Sha256Hex.Normalize(RequireWellFormed(sha256)) + CacheFileExtension);

    /// <summary>
    /// 让选中的配置包在本机生效：下载（或命中缓存）→ 校验 → 合成 → 原子写盘。
    ///
    /// <para><b>C21 的调用契约</b>：<paramref name="selected"/> 必须是<b>本周期刚从 <c>/api/state</c> 读到的那个
    /// <see cref="ConfigOption"/></b>（生产路径上就是 <c>ConfigDataSteps</c> 懒取那次快照里的 <c>configs[]</c> 条目）。
    /// 下载层按<b>它声明的</b> <c>sha256</c> 校验，不再自己回查一次状态 —— 这是 C21 消除"一个周期读三次状态"的方式：
    /// 读 state 的责任在**已经读过 state 的调用方**，快照显式递下来。校验本身一点没松（见 <see cref="ApiClient"/>）。</para>
    ///
    /// <para>永不抛"应用失败"式异常（调用方主动取消除外）：一律返回 <see cref="ConfigApplyOutcome"/>。</para>
    /// </summary>
    public async Task<ConfigApplyOutcome> ApplyAsync(ConfigOption selected, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selected);
        var stopwatch = Stopwatch.StartNew();

        // ① 没有 UserDir（没装 / 从没运行过）→ 拒绝。这一步排在下载之前，所以连缓存目录都不会被建。
        var directory = _userDirectoryLocator.Resolve();
        if (!Directory.Exists(directory.DirectoryPath))
        {
            return Outcome(
                ConfigApplyStatus.RefusedNotInstalled,
                $"{N1mmUserDirectoryLocator.RunOnceHint}（{directory.DirectoryPath} 不存在）：未下载、未改动任何文件",
                selected, directory, sharedIniPath: null, fromCache: false, synthesis: null, stopwatch.Elapsed);
        }

        // ② N1MM 运行中 → 拒绝（D7 硬约束）。同样排在下载之前：AC4 的「不得先写盘再判定」。
        //    只判不问、绝不强杀 —— 本类里没有任何进程终止调用。
        var running = _processChecker.FindRunningN1mmProcess();
        if (running is not null)
        {
            return Outcome(
                ConfigApplyStatus.RefusedN1mmRunning,
                $"N1MM 进程正在运行（{running}），已中止配置切换；未下载、未改动任何文件。请先关闭 N1MM 再重试",
                selected, directory, sharedIniPath: null, fromCache: false, synthesis: null, stopwatch.Elapsed);
        }

        // ③ 形状先判：sha256 会被拼进缓存文件名，含 .. 或分隔符就能写到目录外
        if (!Sha256Hex.IsWellFormed(selected.Sha256))
        {
            return Outcome(
                ConfigApplyStatus.FailedChecksum,
                $"服务器下发的配置包 sha256 不是 64 位十六进制：{selected.Sha256 ?? "<null>"}；拒绝下载（未改动任何文件）",
                selected, directory, sharedIniPath: null, fromCache: false, synthesis: null, stopwatch.Elapsed);
        }

        var sharedIniPath = PathForSha256(selected.Sha256);

        // ④ 缓存命中就不发 HTTP（AC5）；但命中也要**重算哈希**（文件在 ≠ 内容对）
        var fromCache = IsCachedAndVerified(sharedIniPath, selected.Sha256);
        if (!fromCache)
        {
            try
            {
                Directory.CreateDirectory(_cacheRoot);

                // C21：把 option **整份**交给下载层（而不是只给 id 让它自己再去查一次状态）。
                // 校验源仍是这个 option 里服务器声明的 sha256，只是不再多一次 HTTP 往返。
                await _api.DownloadConfigPackageAsync(selected, sharedIniPath, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ConfigPackageChecksumException ex)
            {
                // 坏字节已被下载层丢弃，这里只负责给出结局（AC3）
                return Outcome(
                    ConfigApplyStatus.FailedChecksum,
                    ex.Message,
                    selected, directory, sharedIniPath, fromCache: false, synthesis: null, stopwatch.Elapsed);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (ApiException ex)
            {
                return Outcome(
                    ConfigApplyStatus.FailedDownload,
                    ex.Message,
                    selected, directory, sharedIniPath, fromCache: false, synthesis: null, stopwatch.Elapsed);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
            {
                // 本地写盘失败（磁盘满/目录不可写）与"正文传到一半连接断了"都落在这里：
                // 两者都属"没把文件弄到本地"，结局都是 FailedDownload（不猜是哪一种，只如实报类型与消息）。
                return Outcome(
                    ConfigApplyStatus.FailedDownload,
                    $"配置包未能落到本地（{ex.GetType().Name}）：{ex.Message}；未改动本机 ini",
                    selected, directory, sharedIniPath, fromCache: false, synthesis: null, stopwatch.Elapsed);
            }
        }

        // ⑤ 合成（语义一点不改，全交给 T5 的合成器）：共享层 = 刚下到本地的那个文件
        var synthesis = _synthesizer.Synthesize(sharedIniPath);

        var status = synthesis.Status switch
        {
            ConfigSynthesisStatus.Succeeded => ConfigApplyStatus.Applied,
            ConfigSynthesisStatus.Refused => ConfigApplyStatus.RefusedSynthesis,
            _ => ConfigApplyStatus.FailedSynthesis,
        };

        var message = status == ConfigApplyStatus.Applied
            ? $"配置包 {selected.Name}（{selected.Version}）{(fromCache ? "取自缓存" : "已下载")}并已生效：{synthesis.Message}"
            : $"配置包 {selected.Name}（{selected.Version}）未生效：{synthesis.Describe()}";

        Log(message);
        return Outcome(status, message, selected, directory, sharedIniPath, fromCache, synthesis, stopwatch.Elapsed);
    }

    /// <summary>
    /// 缓存里有这个 sha256 且**内容仍然正确** → true（第二次调用据此跳过下载，AC5）。
    /// 内容不对就删掉重下 —— 缓存被截断/改过时，"文件存在"不是"内容正确"。
    /// </summary>
    private bool IsCachedAndVerified(string path, string sha256)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var actual = Sha256Hex.OfFile(path);
            if (string.Equals(actual, Sha256Hex.Normalize(sha256), StringComparison.Ordinal))
            {
                Log($"配置缓存命中且校验通过：{path}");
                return true;
            }

            Log($"配置缓存哈希不符（{actual}），丢弃重下：{path}");
            File.Delete(path);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log($"检查配置缓存失败（{ex.GetType().Name}）：{path}");
            return false;
        }
    }

    private static ConfigApplyOutcome Outcome(
        ConfigApplyStatus status,
        string message,
        ConfigOption selected,
        N1mmUserDirectory directory,
        string? sharedIniPath,
        bool fromCache,
        ConfigSynthesisOutcome? synthesis,
        TimeSpan elapsed)
        => new(status, message, selected, directory.DirectoryPath, sharedIniPath, fromCache, synthesis, elapsed);

    private void Log(string message) => _log?.Invoke(message);

    /// <summary>形状校验：sha256 会被拼进缓存文件名，含 <c>..</c> 或路径分隔符就能写到目录外。</summary>
    private static string RequireWellFormed(string? sha256)
        => Sha256Hex.IsWellFormed(sha256)
            ? sha256!
            : throw new ArgumentException(
                $"sha256 必须是 64 位十六进制（服务器下发了非法值，拒绝拼路径）：{sha256 ?? "<null>"}",
                nameof(sha256));
}
