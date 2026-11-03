using System.Diagnostics;

namespace ClubN1MM.Client.Update;

/// <summary>
/// 计划任务注册动作的**唯一外部出口**（T13 AC6）。
///
/// 这个接口存在的理由不是"将来好换实现"，而是**测试纪律**：
/// 测试绝不许真注册/真删除本机计划任务，所以 <see cref="ScheduledTaskRegistrar"/> 的每个构造函数
/// 都必须拿到一个实现；测试注入假件，生产注入 <see cref="SchTasksProcessRunner"/>。
/// 有一条反射用例（<c>AC6_the_registrar_cannot_be_built_without_an_injected_runner</c>）把这条钉死。
/// </summary>
public interface IScheduledTaskRunner
{
    /// <param name="fileName">可执行文件名（生产恒为 <c>schtasks.exe</c>）。</param>
    /// <param name="arguments">逐参数（不是一整行字符串 —— 路径里有空格也不用自己加引号）。</param>
    Task<ScheduledTaskRunResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 一次 <c>schtasks</c> 调用的结果。
/// <see cref="Launched"/> 与退出码分开记：进程根本没起来（exe 不在/被策略拦）和"起来了但报错"
/// 是两种失败，绝不能都塌成一个 <c>false</c>。
/// </summary>
/// <param name="Launched">进程是否真的启动起来了。</param>
/// <param name="ExitCode">退出码；没起来时为 <c>-1</c>（不是有效退出码）。</param>
/// <param name="Output">stdout + stderr（诊断用，可能是本地化文本）。</param>
public sealed record ScheduledTaskRunResult(bool Launched, int ExitCode, string Output)
{
    /// <summary>起来了且退出码 0。</summary>
    public bool Succeeded => Launched && ExitCode == 0;

    public static ScheduledTaskRunResult Success(string output = "") => new(true, 0, output);

    public static ScheduledTaskRunResult Completed(int exitCode, string output) => new(true, exitCode, output);

    public static ScheduledTaskRunResult LaunchFailed(string output) => new(false, -1, output);
}

/// <summary>
/// 生产实现：调系统自带 <c>schtasks.exe</c>。
///
/// 刻意用 <c>ArgumentList</c> 而不是拼一整行命令行：XML 路径/任务名里的空格与特殊字符
/// 由运行时负责加引号，不给"引号拼错就静默注册失败"留缝。
/// </summary>
public sealed class SchTasksProcessRunner : IScheduledTaskRunner
{
    /// <summary>Windows 自带的计划任务命令行工具。</summary>
    public const string SchTasksFileName = "schtasks.exe";

    /// <summary>等待上限：<c>schtasks</c> 是本地调用，正常在毫秒级返回。</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    private readonly TimeSpan _timeout;

    public SchTasksProcessRunner(TimeSpan? timeout = null) => _timeout = timeout ?? DefaultTimeout;

    public async Task<ScheduledTaskRunResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                      ?? throw new InvalidOperationException("Process.Start 返回 null（没有可观察的进程）");
        }
        catch (Exception ex)
        {
            // 起不来不是"成功"，但也不是崩溃：交给上层报可读原因 + 退出码 1（AC5）。
            return ScheduledTaskRunResult.LaunchFailed($"无法启动 {fileName}：{ex.GetType().Name} {ex.Message}");
        }

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(_timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

            try
            {
                await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                TryKill(process);
                return ScheduledTaskRunResult.LaunchFailed(
                    $"{fileName} 在 {_timeout.TotalSeconds:F0} 秒内没有退出（已终止它）");
            }

            var output = ((await stdout.ConfigureAwait(false)) + Environment.NewLine + (await stderr.ConfigureAwait(false))).Trim();
            return ScheduledTaskRunResult.Completed(process.ExitCode, output);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            // 进程可能刚好自己退出了；杀不掉不影响"这次调用没成功"的结论
        }
    }
}
