using System.Diagnostics;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;

// T14 C2：<see cref="ClubN1MM.Client.Installer.ProgramInstallService.EnsureInstalledAsync"/> 降为 internal 之后，
// 测试程序集（AssemblyName = Client.Tests）仍需直调它来锁住安装编排本身的行为（单飞/已最新/降级/校验）。
// 这是**测试专用**的可见性延伸，不是产品入口：src/Client 之外除测试程序集外仍然写不出这行调用。
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Client.Tests")]

namespace ClubN1MM.Client.Installer;

/// <summary>
/// 安装链的编排层（T4 AC1–AC5 / SPEC §5.5）。对外只有一个动作：
/// "把本机程序版本对齐到服务器钉住的推荐版"。
///
/// **铁律（T1 用真机换来的）：成功判据只有一条 —— 安装后重读的版本 == 包内版本。**
/// 安装器退出码只写进 <see cref="ProgramInstallOutcome.InstallerExitCode"/> 与日志，
/// 本类里**没有**任何按退出码判失败/回滚的分支。改这一点之前先看 .scratch/evidence/T1.md。
///
/// 另外两条不能省的顺序：
/// ① 装前确认 <c>N1MM*</c> 未运行（T1 实测要求）；
/// ② 下载必须校验后才允许进安装（AC2），校验不符即停手，旧版一动不动（AC4）。
/// </summary>
public sealed class ProgramInstallService
{
    private readonly InstalledVersionProbe _probe;
    private readonly ProgramPackageCache _packageCache;
    private readonly IN1mmProcessChecker _processChecker;
    private readonly IInstallerProcessRunner _installerRunner;
    private readonly string _installerArguments;
    private readonly Action<string>? _log;

    /// <summary>
    /// 单飞闸门：并发触发时只放行一个（AC5 幂等）。用 0 等待的 <c>Wait(0)</c> 而不是排队，
    /// 因为第二次触发**不该**在后台攒一个"稍后再装一次"的请求 —— 那会让幂等变成时序赌博。
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ProgramInstallService(
        InstalledVersionProbe probe,
        ProgramPackageCache packageCache,
        IN1mmProcessChecker processChecker,
        IInstallerProcessRunner installerRunner,
        string installerArguments = ProcessInstallerRunner.DefaultSilentArguments,
        Action<string>? log = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _packageCache = packageCache ?? throw new ArgumentNullException(nameof(packageCache));
        _processChecker = processChecker ?? throw new ArgumentNullException(nameof(processChecker));
        _installerRunner = installerRunner ?? throw new ArgumentNullException(nameof(installerRunner));
        _installerArguments = string.IsNullOrWhiteSpace(installerArguments)
            ? ProcessInstallerRunner.DefaultSilentArguments
            : installerArguments;
        _log = log;
    }

    /// <summary>生产用的静默参数（<c>/S</c>，T1 实测生效）。测试可断言它被原样传给安装器。</summary>
    public string InstallerArguments => _installerArguments;

    /// <summary>
    /// AC1 的第一跳：从 <c>GET /api/state</c> 取推荐程序包，再走完整安装链。
    /// 网络本身失败（<see cref="ApiException"/>）**不**在这里吞成"安装失败"——
    /// 那是"这次检查没做成"（SPEC §5.4），由调用方按自己的超时策略处理。
    /// </summary>
    public async Task<ProgramInstallOutcome> EnsureRecommendedInstalledAsync(
        ApiClient apiClient,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(apiClient);

        var state = await apiClient.GetStateAsync(cancellationToken).ConfigureAwait(false);

        // T6 AC4（D13）：冻结期内**只提示不安装**，且不进下载/安装步骤。
        // 这一跳刻意排在"有没有推荐版"之前：冻结是**时间闸门**，先于一切安装判断 ——
        // 否则将来指针变化时，冻结期仍可能因为某个分支漏过早退而真的装了东西。
        // 判定完全来自服务器的 freeze 字段（AC3）：这里不读本机时钟，客户端钟差 10 分钟也不影响结论。
        if (state.Freeze is { Active: true } freeze)
        {
            return Outcome(
                ProgramInstallStatus.Skipped,
                ProgramInstallReason.Frozen,
                freeze.UntilUtc is { } untilUtc
                    ? $"服务器处于冻结窗口（预计最早 {untilUtc:yyyy-MM-dd HH:mm} UTC 解冻）：本次只提示不安装，未下载、未调用安装器"
                    : "服务器处于冻结窗口（未给出解冻时间）：本次只提示不安装，未下载、未调用安装器",
                expected: null,
                before: null,
                after: null,
                run: null,
                cachePath: null,
                package: null,
                elapsed: TimeSpan.Zero);
        }

        if (state.Program is null)
        {
            return Outcome(
                ProgramInstallStatus.Skipped,
                ProgramInstallReason.NoRecommendedProgram,
                "服务器尚未钉住推荐程序包（D4），本次不安装",
                expected: null,
                before: null,
                after: null,
                run: null,
                cachePath: null,
                package: null,
                elapsed: TimeSpan.Zero);
        }

        return await EnsureInstalledAsync(state.Program, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 把本机版本对齐到 <paramref name="recommended"/>。永不抛"安装失败"式异常，一律返回结论。
    ///
    /// <para><b>T14 C2：它是 <c>internal</c>，不是 <c>public</c>。</b>本入口**没有冻结闸门** ——
    /// 冻结核在 <see cref="EnsureRecommendedInstalledAsync"/> 里（那里才拿得到 <c>/api/state</c> 的 freeze 字段，D13）。
    /// 公开它就等于给出一条"直调即跳过冻结"的路，所以唯一的公开安装入口只能是
    /// <see cref="EnsureRecommendedInstalledAsync"/>。判定顺序与分支一个字没动，改的只有可见性。</para>
    /// </summary>
    internal async Task<ProgramInstallOutcome> EnsureInstalledAsync(
        PackageRef recommended,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recommended);
        var stopwatch = Stopwatch.StartNew();

        // ① 推荐包版本必须可解析：宁可不装，也不猜一个"大概是这版"
        if (!N1mmVersion.TryParse(recommended.Version, out var expected))
        {
            return Outcome(
                ProgramInstallStatus.Failed,
                ProgramInstallReason.InvalidPackageVersion,
                $"推荐包的版本串无法解析为四段版本号：{recommended.Version ?? "<null>"}；未安装",
                expected: null, before: null, after: null, run: null, cachePath: null,
                package: recommended, elapsed: stopwatch.Elapsed);
        }

        // ② 单飞：拿不到闸门说明另一个安装正在跑（AC5）
        if (!_gate.Wait(0))
        {
            return Outcome(
                ProgramInstallStatus.Busy,
                ProgramInstallReason.AlreadyInProgress,
                "已有一次安装流程在进行，本次触发直接返回（不排队、不重复安装）",
                expected, before: null, after: null, run: null, cachePath: null,
                package: recommended, elapsed: stopwatch.Elapsed);
        }

        try
        {
            return await RunLockedAsync(recommended, expected, stopwatch, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ProgramInstallOutcome> RunLockedAsync(
        PackageRef recommended,
        N1mmVersion expected,
        Stopwatch stopwatch,
        CancellationToken cancellationToken)
    {
        // ③ 本机现状
        var before = _probe.Probe();
        _log?.Invoke($"安装前：{before.Describe()}");

        if (before.IsInstalled && before.Version == expected)
        {
            // AC5 的顺序幂等：已是推荐版 → 不下载、不调安装器
            return Outcome(
                ProgramInstallStatus.Skipped,
                ProgramInstallReason.AlreadyAtRecommended,
                $"本机版本 {before.Version} 已等于推荐版，无需安装（未下载、未调用安装器）",
                expected, before, after: before, run: null, cachePath: null,
                package: recommended, elapsed: stopwatch.Elapsed);
        }

        if (before.IsInstalled && before.Version > expected)
        {
            // D12：只自动升；降级必须人确认。这里**不做**任何安装动作，也不做自动回滚。
            return Outcome(
                ProgramInstallStatus.Skipped,
                ProgramInstallReason.NewerVersionRequiresConfirmation,
                $"本机版本 {before.Version} 高于推荐版 {expected}：降级需人工确认（D12），未自动安装",
                expected, before, after: before, run: null, cachePath: null,
                package: recommended, elapsed: stopwatch.Elapsed);
        }

        // ④ 装前确认 N1MM 未运行（T1 实测要求）；不强制终止别人的进程
        var running = _processChecker.FindRunningN1mmProcess();
        if (running is not null)
        {
            return Outcome(
                ProgramInstallStatus.Failed,
                ProgramInstallReason.N1mmRunning,
                $"N1MM 进程正在运行（{running}），已中止安装；请先关闭 N1MM 再重试（旧版仍可用）",
                expected, before, after: before, run: null, cachePath: null,
                package: recommended, elapsed: stopwatch.Elapsed);
        }

        // ⑤ 取包并校验（AC1/AC2）：不过校验就到此为止，绝不进安装
        var fetched = await _packageCache.EnsureVerifiedAsync(recommended, cancellationToken).ConfigureAwait(false);
        if (!fetched.Success)
        {
            return Outcome(
                ProgramInstallStatus.Failed,
                MapCacheReason(fetched.Reason),
                $"包未通过校验：{fetched.Detail}；未调用安装器（旧版仍可用）",
                expected, before, after: before, run: null, cachePath: null,
                package: recommended, elapsed: stopwatch.Elapsed);
        }

        // ⑥ 跑安装器（只记录退出码）
        var run = await _installerRunner
            .RunAsync(fetched.Path!, _installerArguments, cancellationToken)
            .ConfigureAwait(false);
        _log?.Invoke(run.Describe());

        // ⑦ 唯一判据：重读版本
        var after = _probe.Probe();
        _log?.Invoke($"安装后：{after.Describe()}");

        var confirmed = after.IsInstalled && after.Version == expected;
        if (confirmed)
        {
            return Outcome(
                ProgramInstallStatus.Succeeded,
                ProgramInstallReason.InstalledVersionConfirmed,
                $"安装完成：本机版本 {after.Version}（期望 {expected}）；安装器退出码 {ExitText(run)}（仅诊断，T1 实测存在「退出码 1223 但安装成功」）",
                expected, before, after, run, fetched.Path, package: recommended, elapsed: stopwatch.Elapsed);
        }

        // AC4：旧版可用（本模块不卸载、不覆盖安装目录、不回滚，失败即停手）
        var reason = run.Launched
            ? ProgramInstallReason.VersionNotChanged
            : ProgramInstallReason.InstallerLaunchFailed;

        return Outcome(
            ProgramInstallStatus.Failed,
            reason,
            run.Launched
                ? $"安装未生效：安装后重读版本为 {VersionText(after)}，期望 {expected}；安装器退出码 {ExitText(run)}（仅诊断）；本机 {VersionText(before)} 未受影响，旧版仍可用"
                : $"安装器未能启动：{run.Diagnostic}；本机 {VersionText(before)} 未受影响，旧版仍可用",
            expected, before, after, run, fetched.Path, package: recommended, elapsed: stopwatch.Elapsed);
    }

    private static ProgramInstallReason MapCacheReason(PackageCacheReason reason) => reason switch
    {
        PackageCacheReason.InvalidSha256 => ProgramInstallReason.InvalidSha256,
        PackageCacheReason.HashMismatch => ProgramInstallReason.HashMismatch,
        PackageCacheReason.SizeMismatch => ProgramInstallReason.SizeMismatch,
        PackageCacheReason.DownloadFailed => ProgramInstallReason.DownloadFailed,
        PackageCacheReason.IoFailed => ProgramInstallReason.CacheUnavailable,
        // CachedVerified / Downloaded 不该走到失败分支；若走到，说明调用方搞错了，如实归到缓存故障
        _ => ProgramInstallReason.CacheUnavailable,
    };

    private static string ExitText(InstallerRunResult run)
        => run.ExitCode?.ToString() is { } exit ? exit : "无（未启动或未取到）";

    private static string VersionText(InstalledVersionResult? result)
        => result is { IsInstalled: true, Version: { } version } ? version.ToString() : "未读到版本";

    private static ProgramInstallOutcome Outcome(
        ProgramInstallStatus status,
        ProgramInstallReason reason,
        string message,
        N1mmVersion? expected,
        InstalledVersionResult? before,
        InstalledVersionResult? after,
        InstallerRunResult? run,
        string? cachePath,
        PackageRef? package,
        TimeSpan elapsed)
        => new(
            status,
            reason,
            message,
            expected,
            before?.Version,
            after?.Version,
            run?.ExitCode,
            cachePath,
            package?.Sha256,
            elapsed);
}
