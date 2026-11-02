namespace ClubN1MM.Client.Installer;

/// <summary>
/// 跑一次安装器的结果。
///
/// ⚠ <see cref="ExitCode"/> **只作诊断**（T1 实测：更新包返回 1223 <c>ERROR_CANCELLED</c> 却装成功）。
/// 判定安装成败的地方在 <see cref="ProgramInstallService"/>，那里只看"安装后重读的版本"。
/// 谁把本属性接进失败/回滚判断，就是把这票的结论反向推翻了。
/// </summary>
public sealed record InstallerRunResult(
    bool Launched,
    int? ExitCode,
    bool TimedOut,
    TimeSpan Duration,
    string Diagnostic)
{
    /// <summary>连进程都没起来（文件不存在、UAC 被拒、端口占用之类）。此时没有任何退出码可报。</summary>
    public static InstallerRunResult NotLaunched(string diagnostic, TimeSpan duration)
        => new(false, null, false, duration, diagnostic);

    /// <summary>一句话诊断（含退出码），可直接进日志/UI。</summary>
    public string Describe()
    {
        if (!Launched)
        {
            return $"安装器未启动：{Diagnostic}";
        }

        var exit = ExitCode?.ToString() ?? "无";
        var timedOut = TimedOut ? "（等待超时）" : string.Empty;
        return $"安装器已退出：退出码 {exit}{timedOut}，耗时 {Duration.TotalSeconds:F1}s；{Diagnostic}";
    }
}

/// <summary>启动安装器并等它退出（实现无关：真进程 / 测试里的替身）。</summary>
public interface IInstallerProcessRunner
{
    Task<InstallerRunResult> RunAsync(
        string installerPath,
        string arguments,
        CancellationToken cancellationToken = default);
}
