using System.ComponentModel;
using System.Diagnostics;

namespace ClubN1MM.Client.Installer;

/// <summary>
/// 真进程实现：起安装器、等它退出、把退出码记下来（SPEC §5.5 第 3 步 / D9 提权）。
///
/// 两个刻意的取舍：
///
/// ① <c>elevate = true</c> 时用 <c>UseShellExecute + Verb=runas</c>（D9 默认路径：一次 UAC 弹窗）。
///    本机 UAC 已禁用（CONTEXT.md 环境事实），因此真机实测时不会弹窗；自动化测试一律
///    <c>elevate = false</c>（直接 CreateProcess 一个假安装器 .cmd），绝不触发 UAC。
/// ② 起不来（文件不存在 / UAC 被用户拒绝 / Win32 错误）**不抛异常**，而是返回
///    <see cref="InstallerRunResult.NotLaunched"/> —— 因为最终判据是"安装后版本有没有变"，
///    连"起不来"都必须让编排层去复查版本后再下结论（T1 的 1223 就说明启动失败与安装失败不是一回事）。
/// </summary>
public sealed class ProcessInstallerRunner : IInstallerProcessRunner
{
    /// <summary>NSIS 静默开关（T1 实测生效：完整包 ~14s，更新包 ~1.5s）。</summary>
    public const string DefaultSilentArguments = "/S";

    /// <summary>真机安装的等待上限：完整包实测 14s，留足两个数量级。</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(10);

    private readonly TimeSpan _timeout;
    private readonly bool _elevate;
    private readonly Action<string>? _log;

    public ProcessInstallerRunner(TimeSpan? timeout = null, bool elevate = true, Action<string>? log = null)
    {
        _timeout = timeout ?? DefaultTimeout;
        _elevate = elevate;
        _log = log;
    }

    /// <summary>是否走 UAC 提权（生产默认 true；测试用 false）。</summary>
    public bool Elevates => _elevate;

    public async Task<InstallerRunResult> RunAsync(
        string installerPath,
        string arguments,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(installerPath))
        {
            return InstallerRunResult.NotLaunched("安装包路径为空", TimeSpan.Zero);
        }

        if (!File.Exists(installerPath))
        {
            return InstallerRunResult.NotLaunched($"安装包不存在：{installerPath}", TimeSpan.Zero);
        }

        var stopwatch = Stopwatch.StartNew();

        var startInfo = new ProcessStartInfo(installerPath)
        {
            Arguments = arguments ?? string.Empty,
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? Environment.CurrentDirectory,
            UseShellExecute = _elevate,
            CreateNoWindow = !_elevate,
        };

        if (_elevate)
        {
            // D9：默认路径是"成员在 UAC 处点一次是"
            startInfo.Verb = "runas";
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                      ?? throw new InvalidOperationException("Process.Start 返回 null（没有可观察的进程）");
        }
        catch (Win32Exception ex)
        {
            // 1223 = ERROR_CANCELLED（UAC 被拒）是最常见的一种；一律记诊断，由版本复查定结局
            _log?.Invoke($"安装器启动失败：Win32 {ex.NativeErrorCode} {ex.Message}");
            return InstallerRunResult.NotLaunched(
                $"安装器启动失败：Win32Exception {ex.NativeErrorCode}（{ex.Message}）",
                stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"安装器启动失败：{ex.GetType().Name} {ex.Message}");
            return InstallerRunResult.NotLaunched(
                $"安装器启动失败：{ex.GetType().Name} {ex.Message}",
                stopwatch.Elapsed);
        }

        using (process)
        {
            using var timeoutCts = new CancellationTokenSource(_timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            var timedOut = false;
            try
            {
                await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                // 等不到退出：不谎报成功，也不强杀（安装器可能需要交互/重启）
                timedOut = true;
            }
            catch (OperationCanceledException)
            {
                // 调用方主动取消（关窗/退出）：如实上抛，不把取消伪装成安装结论
                throw;
            }

            int? exitCode = null;
            if (!timedOut)
            {
                try
                {
                    exitCode = process.ExitCode;
                }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
                {
                    // 拿不到退出码是允许的：它本来就只是诊断信息
                }
            }

            var diagnostic = timedOut
                ? $"等待安装器退出超时（{_timeout.TotalMinutes:F0} 分钟）"
                : "已等到安装器退出";

            _log?.Invoke($"安装器退出：exit={exitCode?.ToString() ?? "无"}，耗时 {stopwatch.Elapsed.TotalSeconds:F1}s");

            return new InstallerRunResult(true, exitCode, timedOut, stopwatch.Elapsed, diagnostic);
        }
    }
}
