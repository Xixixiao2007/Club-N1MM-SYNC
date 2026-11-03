using System.Globalization;
using System.Text;

namespace ClubN1MM.Client.Update;

/// <summary>
/// <c>ClubN1MM.Client.exe --register-task</c> / <c>--unregister-task</c> 的执行器（T13 AC4/AC5）。
///
/// 与 <see cref="UpdateCheckRunner"/> 同构：把"判参数 → 做事 → 打状态 → 给退出码"放在**可测的普通类**里，
/// <c>Program.Main</c> 只负责 <c>return</c>，且两个分支都排在 WinForms 初始化之前。
///
/// 输出契约（脚本要靠它判事，所以形状固定）：
/// <code>
/// status: Registered | RegisterFailed | Removed | NotRegistered | UnregisterFailed | ConflictingCommand | NoCommand
/// task: ClubN1MM\UpdateCheck
/// message: &lt;给人和脚本看的可读原因&gt;
/// </code>
/// 整份输出保证纯 ASCII：非 ASCII 字符（比如 schtasks 的中文报错）无损转成 <c>\uXXXX</c>。
/// 这既是 AC4 的"ASCII 状态行"，也让<em>原因本身</em>在 GBK 控制台 / UTF-8 管道里都不会变乱码。
/// </summary>
public static class ScheduledTaskCommandRunner
{
    /// <summary>注册开关。精确匹配（见 <see cref="IsRequested"/>）。</summary>
    public const string RegisterFlag = "--register-task";

    /// <summary>卸载开关。精确匹配。</summary>
    public const string UnregisterFlag = "--unregister-task";

    /// <summary>参数里是否有任一计划任务开关。</summary>
    public static bool IsRequested(IReadOnlyList<string>? args)
        => IsRegisterRequested(args) || IsUnregisterRequested(args);

    /// <summary>参数里是否有 <c>--register-task</c>（精确匹配，不放宽前缀/大小写 —— 理由同 <see cref="UpdateCheckRunner"/>）。</summary>
    public static bool IsRegisterRequested(IReadOnlyList<string>? args) => HasFlag(args, RegisterFlag);

    /// <summary>参数里是否有 <c>--unregister-task</c>（精确匹配）。</summary>
    public static bool IsUnregisterRequested(IReadOnlyList<string>? args) => HasFlag(args, UnregisterFlag);

    /// <summary>
    /// 执行一次注册或卸载，把状态打成 stdout，返回退出码（成功 0 / 失败 1）。
    /// 两个开关同时出现视为冲突：不许"挑一个默默执行"。
    /// </summary>
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        ScheduledTaskRegistrar registrar,
        ScheduledTaskDefinition definition,
        TextWriter output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(registrar);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(output);

        var wantsRegister = IsRegisterRequested(args);
        var wantsUnregister = IsUnregisterRequested(args);

        if (wantsRegister && wantsUnregister)
        {
            Write(output, "ConflictingCommand", "both --register-task and --unregister-task were given; pass exactly one");
            return 1;
        }

        if (!wantsRegister && !wantsUnregister)
        {
            // 正常不会走到这里（Program.Main 先判 IsRequested），但默认分支不能假装成功。
            Write(output, "NoCommand", "neither --register-task nor --unregister-task was given");
            return 1;
        }

        var result = wantsRegister
            ? await registrar.RegisterAsync(definition, cancellationToken).ConfigureAwait(false)
            : await registrar.UnregisterAsync(cancellationToken).ConfigureAwait(false);

        Write(output, result.Outcome.ToString(), result.Message);
        return result.ExitCode;
    }

    private static bool HasFlag(IReadOnlyList<string>? args, string flag)
        => args is not null && args.Any(arg => string.Equals(arg, flag, StringComparison.Ordinal));

    private static void Write(TextWriter output, string status, string message)
    {
        output.WriteLine($"status: {ForScript(status)}");
        output.WriteLine($"task: {ForScript(ScheduledTaskDefinition.TaskName)}");
        output.WriteLine($"message: {ForScript(message)}");
    }

    /// <summary>
    /// 把任意文本压成"脚本友好"的 ASCII：控制字符变空格，非 ASCII 变 <c>\uXXXX</c>。
    /// 用转义而不是替换成 <c>?</c>，是为了在纯 ASCII 的前提下**仍然可读**（可以还原原文）。
    /// </summary>
    private static string ForScript(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "-";
        }

        var builder = new StringBuilder(text.Length);

        foreach (var c in text)
        {
            if (c is '\r' or '\n' or '\t')
            {
                builder.Append(' ');
            }
            else if (c < 0x20 || c > 0x7E)
            {
                builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }
}
