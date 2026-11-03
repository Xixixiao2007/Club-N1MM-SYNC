using System.Text;

namespace ClubN1MM.Client.Update;

/// <summary>计划任务注册/卸载的结局（AC4/AC5）。</summary>
public enum ScheduledTaskOutcome
{
    /// <summary>写入/覆盖成功（幂等：已存在时靠 <c>/f</c> 覆盖，不产生第二个任务）。</summary>
    Registered,

    /// <summary>注册失败：找不到 exe、写 XML 失败、<c>schtasks</c> 非零退出、进程起不来。</summary>
    RegisterFailed,

    /// <summary>已存在的任务被移除。</summary>
    Removed,

    /// <summary>卸载时本来就没有这个任务 —— 目标状态已达，所以退出码仍是 0（AC4）。</summary>
    NotRegistered,

    /// <summary>卸载失败：查不到状态，或 <c>schtasks /delete</c> 非零退出。</summary>
    UnregisterFailed,
}

/// <param name="Outcome">结局。</param>
/// <param name="Message">给人和脚本看的可读原因（英文 ASCII，见 <see cref="ScheduledTaskCommandRunner"/>）。</param>
public sealed record ScheduledTaskResult(ScheduledTaskOutcome Outcome, string Message)
{
    /// <summary>"目标状态已达"：成功注册 / 已移除 / 本来就没有，都算。</summary>
    public bool Succeeded
        => Outcome is ScheduledTaskOutcome.Registered
            or ScheduledTaskOutcome.Removed
            or ScheduledTaskOutcome.NotRegistered;

    /// <summary>AC4：成功 0、失败 1。</summary>
    public int ExitCode => Succeeded ? 0 : 1;
}

/// <summary>
/// 把一份 <see cref="ScheduledTaskDefinition"/> 变成"本机真的有一条计划任务"（T13 AC1/AC4/AC5）。
///
/// 它的外部副作用只有两件：写一个临时 XML 文件（用完就删）、经 <see cref="IScheduledTaskRunner"/>
/// 调 <c>schtasks</c>。**没有** <c>Process.Start</c>、没有注册表、没有 COM ——
/// 所以在测试里注入假执行器就等于"绝不碰本机任务列表"（AC6）。
/// </summary>
public sealed class ScheduledTaskRegistrar
{
    private readonly IScheduledTaskRunner _runner;
    private readonly Func<string> _xmlPathFactory;

    /// <param name="runner">外部出口（生产：<see cref="SchTasksProcessRunner"/>；测试：假件）。**必填**。</param>
    /// <param name="xmlPathFactory">临时 XML 路径工厂（测试注入固定路径以便断言）。</param>
    public ScheduledTaskRegistrar(IScheduledTaskRunner runner, Func<string>? xmlPathFactory = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _xmlPathFactory = xmlPathFactory ?? ScheduledTaskDefinition.NewTemporaryXmlPath;
    }

    /// <summary>生产装配：真 <c>schtasks</c>。只有 <c>Program.Main</c> 该调它。</summary>
    public static ScheduledTaskRegistrar CreateDefault() => new(new SchTasksProcessRunner());

    /// <summary>
    /// 注册（或覆盖）计划任务。
    /// 失败一律返回 <see cref="ScheduledTaskOutcome.RegisterFailed"/> 并带上可读原因 —— **不许静默吞成成功**（AC5）。
    /// </summary>
    public async Task<ScheduledTaskResult> RegisterAsync(
        ScheduledTaskDefinition definition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);

        // 先验 exe：注册一条"永远跑不起来"的任务比不注册更糟 —— 它看起来装好了，实际静默失效。
        if (string.IsNullOrWhiteSpace(definition.ExecutablePath) || !File.Exists(definition.ExecutablePath))
        {
            return new ScheduledTaskResult(
                ScheduledTaskOutcome.RegisterFailed,
                $"executable not found: '{definition.ExecutablePath}' (the scheduled task would never run; fix the install or pass the real client path)");
        }

        var xmlPath = _xmlPathFactory();

        try
        {
            WriteXmlFile(xmlPath, definition.BuildXml());

            var result = await _runner
                .RunAsync(
                    SchTasksProcessRunner.SchTasksFileName,
                    definition.CreateArguments(xmlPath),
                    cancellationToken)
                .ConfigureAwait(false);

            if (!result.Succeeded)
            {
                var how = result.Launched ? $"exit={result.ExitCode}" : "could not launch schtasks";
                return new ScheduledTaskResult(
                    ScheduledTaskOutcome.RegisterFailed,
                    $"schtasks /create failed ({how}): {result.Output}");
            }

            return new ScheduledTaskResult(
                ScheduledTaskOutcome.Registered,
                $"registered {ScheduledTaskDefinition.TaskName} -> '{definition.ExecutablePath} {ScheduledTaskDefinition.CheckArgument}' as {definition.UserName} (InteractiveToken, LeastPrivilege)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ScheduledTaskResult(
                ScheduledTaskOutcome.RegisterFailed,
                $"could not write the task XML to '{xmlPath}': {ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            TryDelete(xmlPath);
        }
    }

    /// <summary>
    /// 移除计划任务。先 <c>/query</c> 再 <c>/delete</c>：
    /// 靠解析本地化错误文本来判断"本来就没有"不可靠（本机中文输出 + 控制台是 GBK），查询的退出码才是硬判据。
    /// </summary>
    public async Task<ScheduledTaskResult> UnregisterAsync(CancellationToken cancellationToken = default)
    {
        var query = await _runner
            .RunAsync(SchTasksProcessRunner.SchTasksFileName, ScheduledTaskDefinition.QueryArguments(), cancellationToken)
            .ConfigureAwait(false);

        if (!query.Launched)
        {
            return new ScheduledTaskResult(
                ScheduledTaskOutcome.UnregisterFailed,
                $"could not launch schtasks, so the task state is unknown: {query.Output}");
        }

        if (!query.Succeeded)
        {
            return new ScheduledTaskResult(
                ScheduledTaskOutcome.NotRegistered,
                $"{ScheduledTaskDefinition.TaskName} was not registered; nothing to remove (exit={query.ExitCode})");
        }

        var deleted = await _runner
            .RunAsync(SchTasksProcessRunner.SchTasksFileName, ScheduledTaskDefinition.DeleteArguments(), cancellationToken)
            .ConfigureAwait(false);

        if (!deleted.Succeeded)
        {
            var how = deleted.Launched ? $"exit={deleted.ExitCode}" : "could not launch schtasks";
            return new ScheduledTaskResult(
                ScheduledTaskOutcome.UnregisterFailed,
                $"schtasks /delete failed ({how}): {deleted.Output}");
        }

        return new ScheduledTaskResult(
            ScheduledTaskOutcome.Removed,
            $"removed {ScheduledTaskDefinition.TaskName}");
    }

    /// <summary>
    /// 写 XML：UTF-8 **无 BOM**。内容是纯 ASCII（<see cref="ScheduledTaskDefinition.BuildXml"/> 保证），
    /// 所以落盘字节也全是 ASCII；无 BOM 是刻意的 —— schtasks 对带 BOM 的 XML 处理因版本而异。
    /// </summary>
    private static void WriteXmlFile(string path, string xml)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, xml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 删不掉临时文件不影响注册结论（内容是公开信息：exe 路径 + 任务名）
        }
    }
}
