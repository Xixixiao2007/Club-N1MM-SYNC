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
    public static async Task<int> RunAsync(
        UpdateCycle cycle,
        TextWriter output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cycle);
        ArgumentNullException.ThrowIfNull(output);

        var outcome = await cycle.RunOnceAsync(cancellationToken).ConfigureAwait(false);
        Write(outcome, output);
        return ExitCodeFor(outcome.Status);
    }

    /// <summary>
    /// stdout 的形状（三条定长键，脚本可 grep）：<c>status</c> / <c>reason</c> / <c>message</c>。
    /// 没有安装结局时 <c>reason</c> 写 <c>-</c>，保持行数固定。
    /// </summary>
    private static void Write(UpdateCycleOutcome outcome, TextWriter output)
    {
        output.WriteLine($"status: {outcome.Status}");
        output.WriteLine($"reason: {(outcome.Install is { } install ? install.Reason.ToString() : "-")}");
        output.WriteLine($"message: {outcome.Message}");
    }
}
