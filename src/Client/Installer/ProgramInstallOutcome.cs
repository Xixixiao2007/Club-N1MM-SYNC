using ClubN1MM.Client.Versioning;

namespace ClubN1MM.Client.Installer;

/// <summary>一次安装触发的结局。</summary>
public enum ProgramInstallStatus
{
    /// <summary>什么都不用做（已是推荐版 / 推荐版更旧需人工确认 / 服务器未钉推荐版）。</summary>
    Skipped,

    /// <summary>安装后重读版本等于推荐版（AC3 的唯一成功判据）。</summary>
    Succeeded,

    /// <summary>失败，且旧版未被触碰（AC4）。</summary>
    Failed,

    /// <summary>已有一个安装流程在跑，本次触发直接返回（AC5 并发幂等）。</summary>
    Busy,
}

/// <summary>结局的原因（机器可判值；UI 文案另走 <see cref="ProgramInstallOutcome.Message"/>）。</summary>
public enum ProgramInstallReason
{
    /// <summary>本机版本已等于推荐版 → 不重复安装（AC5）。</summary>
    AlreadyAtRecommended,

    /// <summary>本机版本高于推荐版 → 降级要人确认，不自动做（D12）。</summary>
    NewerVersionRequiresConfirmation,

    /// <summary>
    /// 服务器处于冻结窗口（D13）：本次**只提示不安装**，连包都不下（T6 AC4）。
    /// 状态是 <see cref="ProgramInstallStatus.Skipped"/> —— 这不是失败，是"现在不该动"。
    /// </summary>
    Frozen,

    /// <summary>服务器还没钉推荐程序包（D4）。</summary>
    NoRecommendedProgram,

    /// <summary>安装器已退出，且重读版本已等于推荐版（AC3）。</summary>
    InstalledVersionConfirmed,

    /// <summary>推荐包版本串不可解析。</summary>
    InvalidPackageVersion,

    /// <summary>安装前发现 <c>N1MM*</c> 在运行。</summary>
    N1mmRunning,

    /// <summary>服务器下发的 sha256 形状非法。</summary>
    InvalidSha256,

    /// <summary>下载内容的 sha256 与声明不符（AC2）。</summary>
    HashMismatch,

    /// <summary>下载内容的字节数与声明不符。</summary>
    SizeMismatch,

    /// <summary>下载失败（HTTP/网络）。</summary>
    DownloadFailed,

    /// <summary>本地缓存目录不可用。</summary>
    CacheUnavailable,

    /// <summary>安装器进程没能起来。</summary>
    InstallerLaunchFailed,

    /// <summary>安装器跑完了，但重读版本没变（AC3/AC4）。</summary>
    VersionNotChanged,

    /// <summary>另一个安装流程正在跑（AC5）。</summary>
    AlreadyInProgress,
}

/// <summary>
/// 给 UI 的安装结论（T4 AC4：把退出码与原因报出去）。
///
/// 刻意保留 <see cref="InstallerExitCode"/> 但不提供任何"按退出码判成败"的成员：
/// 它只是诊断（T1：1223 却装成功）。详见 <see cref="InstallerRunResult"/>。
/// </summary>
public sealed record ProgramInstallOutcome(
    ProgramInstallStatus Status,
    ProgramInstallReason Reason,
    string Message,
    N1mmVersion? ExpectedVersion,
    N1mmVersion? VersionBefore,
    N1mmVersion? VersionAfter,
    int? InstallerExitCode,
    string? CachePath,
    string? PackageSha256,
    TimeSpan Elapsed)
{
    /// <summary>成功或无需动作（对调用方都是"不用管了"）。</summary>
    public bool IsSuccess => Status is ProgramInstallStatus.Succeeded or ProgramInstallStatus.Skipped;

    public bool IsFailure => Status is ProgramInstallStatus.Failed;

    /// <summary>一行诊断（日志/UI 都能用）。</summary>
    public string Describe() => $"[{Status}/{Reason}] {Message}";
}
