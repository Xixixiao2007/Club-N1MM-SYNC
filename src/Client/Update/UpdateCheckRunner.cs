namespace ClubN1MM.Client.Update;

/// <summary>
/// <c>ClubN1MM.Client.exe --check</c> 的执行器（T12 AC3/AC4/AC5）。
///
/// 三件事刻意都放在**可测的普通类**里，<c>Program.Main</c> 只负责 <c>return</c>：
/// ① 判参数（<see cref="IsRequested"/>）；② 跑一次周期；③ 把结局打到 stdout 并给退出码。
/// 这里**没有任何 WinForms 类型** —— 命令行分支因此天然不会走到 <c>Application.Run</c>。
/// </summary>
public static class UpdateCheckRunner
{
    /// <summary>命令行开关。精确匹配（见 <see cref="IsRequested"/>）。</summary>
    public const string Flag = "--check";

    /// <summary>
    /// 参数里是否有 <c>--check</c>。
    /// 只做**精确**匹配（<see cref="StringComparison.Ordinal"/>）：这是接线开关，
    /// 放宽成前缀/忽略大小写会让将来某个 <c>--check-xxx</c> 被悄悄当成"跑一次周期"。
    /// </summary>
    public static bool IsRequested(IReadOnlyList<string>? args)
        => args is not null && args.Any(arg => string.Equals(arg, Flag, StringComparison.Ordinal));

    /// <summary>
    /// AC4 的三档退出码（供计划任务/脚本判定）：
    /// <c>0</c> = 成功或无需动作（含已最新/冻结中/无推荐版/降级需确认/Busy）；
    /// <c>1</c> = 失败（下载/校验/安装失败，以及"这次检查没做成"）；
    /// <c>2</c> = 未注册（没配置，不是失败，也不是崩溃）。
    /// </summary>
    public static int ExitCodeFor(UpdateCycleStatus status) => status switch
    {
        UpdateCycleStatus.Succeeded or UpdateCycleStatus.Skipped or UpdateCycleStatus.Busy => 0,
        UpdateCycleStatus.Failed or UpdateCycleStatus.CheckFailed => 1,
        UpdateCycleStatus.NotEnrolled => 2,

        // 将来加了新状态却忘了给它定退出码 → 炸出来，而不是悄悄落进某个档位。
        _ => throw new ArgumentOutOfRangeException(
            nameof(status),
            status,
            "未定义的更新周期状态：T12 没有给它约定退出码"),
    };

    /// <summary>
    /// 跑一次周期 → 把结局写进 <paramref name="output"/> → 返回退出码。
    /// 不弹窗、不建窗体、不改任何 UI 状态。
    /// </summary>
    /// <param name="cycle">要跑的一次周期。</param>
    /// <param name="output">stdout（生产是 <see cref="Console.Out"/>，测试是 <see cref="StringWriter"/>）。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <param name="log">
    /// T15 AC3：结局落盘的出口。**null = 不写日志**（既有 3 处调用点就是这个形态，行为一字不变）。
    /// 写日志失败（含实现抛异常）**不得**影响退出码 —— 日志是观测，不是功能。
    /// </param>
    public static async Task<int> RunAsync(
        UpdateCycle cycle,
        TextWriter output,
        CancellationToken cancellationToken = default,
        IUpdateCheckLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(cycle);
        ArgumentNullException.ThrowIfNull(output);

        var outcome = await cycle.RunOnceAsync(cancellationToken).ConfigureAwait(false);
        Write(outcome, output);

        var exitCode = ExitCodeFor(outcome.Status);

        if (log is not null)
        {
            try
            {
                log.TryAppend(outcome, exitCode);
            }
            catch (Exception)
            {
                // AC3 的承诺要是**结构性的**：不依赖某个日志实现自觉。
                // 先打 stdout、再写日志、最后返回 —— stdout 形状与退出码语义都不许动。
            }
        }

        return exitCode;
    }

    /// <summary>
    /// stdout 的形状（定长键，脚本可 grep）：既有三行 <c>status</c> / <c>reason</c> / <c>message</c>
    /// <b>原样不动</b>，然后 C14 在末尾追加两行 <c>config</c> / <c>data</c>。
    ///
    /// <para><b>为什么追加在末尾而不是插进中间</b>：既有三行的顺序与位置是 T12/T15 的契约，
    /// 追加在末尾让"原有行不变"可以被逐字比对；新行只增不改。</para>
    ///
    /// <para><b>C14 AC4</b>：值是各自结局枚举的<b>稳定名</b>（<c>Applied</c> / <c>RefusedNotInstalled</c> /
    /// <c>Skipped</c> / <c>NotOffered</c> / …），纯 ASCII，不加中文；合成结局（<c>null</c>）写占位符
    /// <c>-</c>，保持行数固定 —— 与 <c>reason: -</c> 同一套习惯。</para>
    /// </summary>
    private static void Write(UpdateCycleOutcome outcome, TextWriter output)
    {
        output.WriteLine($"status: {outcome.Status}");
        output.WriteLine($"reason: {(outcome.Install is { } install ? install.Reason.ToString() : "-")}");
        output.WriteLine($"message: {outcome.Message}");

        // C14：配置落地 / 数据落地的结局（AC4）。行数固定、值纯 ASCII。
        output.WriteLine($"config: {outcome.Config?.Status ?? "-"}");
        output.WriteLine($"data: {outcome.Data?.Status ?? "-"}");
    }
}
