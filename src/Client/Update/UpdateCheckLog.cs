using System.Globalization;
using System.Text;
using ClubN1MM.Client.Storage;

namespace ClubN1MM.Client.Update;

/// <summary>
/// `--check` / 自动注册的**结局观测**出口（T15 AC2/AC3）。
///
/// 它存在的理由只有一条：后台计划任务跑完没人看 stdout，所以"昨晚为什么没更新"必须有个落盘痕迹。
/// 因此它被刻意设计成"可失败的观测"：两个 <c>TryAppend</c> **永不抛**，只返回 bool；
/// 任何调用方都不得因为它失败而改变自己的退出码或结论。
/// </summary>
/// <remarks>
/// 这个接口被单列出来，是为了让 <see cref="UpdateCheckRunner"/> 与 <see cref="Enrollment.EnrollmentService"/>
/// 都能在**不碰文件系统**的前提下被测试（测试注入假件：记录调用 / 抛异常 / 断言不写）。
/// </remarks>
public interface IUpdateCheckLog
{
    /// <summary>追加一行"一次 <c>--check</c> 的结局"（AC3）。</summary>
    /// <param name="outcome">周期结局（status 用它的枚举名，reason 用安装结局的枚举名）。</param>
    /// <param name="exitCode">本次 <c>--check</c> 的退出码（0/1/2），与 stdout 的语义一致。</param>
    /// <returns>true = 真写进去了；false = 写失败（调用方不得据此改退出码）。**永不抛**。</returns>
    bool TryAppend(UpdateCycleOutcome outcome, int exitCode);

    /// <summary>追加一行"enroll 时自动注册的结局"（AC2 的"写进日志"）。</summary>
    /// <returns>同上：只报告成败，**永不抛**。</returns>
    bool TryAppend(ScheduledTaskResult registration);
}

/// <summary>
/// 有界的单行日志：`%LOCALAPPDATA%\ClubN1MM\update-check.log`（与 settings.json 同目录）。
///
/// 行格式（恰好四项，脚本可 grep）：
/// <code>
/// 2026-11-03T09:15:42Z status=Skipped reason=Frozen exit=0
/// </code>
/// <list type="bullet">
///   <item><b>UTC ISO-8601</b>：固定宽度 + 显式 <c>Z</c>，跨时区/跨机器可比较。</item>
///   <item><b>status</b>：<c>--check</c> 行用 <see cref="UpdateCycleStatus"/> 枚举名，
///         注册行用 <see cref="ScheduledTaskOutcome"/> 枚举名（票尾第 6 条的词表，不新造一套）。</item>
///   <item><b>reason</b>：与 stdout 的 <c>reason:</c> 行同义；没有安装结局时写 <c>-</c>。</item>
///   <item><b>exit</b>：<see cref="UpdateCheckRunner.ExitCodeFor"/> 或 <see cref="ScheduledTaskResult.ExitCode"/>。</item>
/// </list>
///
/// <para><b>有界</b>：单文件上限 <see cref="MaxBytes"/>（64 KB），超限时从**行首**截断、只保留尾部
/// （按行对齐 —— 宁可少一行，不留半行）。单行长度由 <see cref="MaxReasonLength"/> 兜住，
/// 所以"保尾部"永远能保住最近若干条记录，不会退化成砍字节。</para>
///
/// <para><b>令牌纪律</b>（票尾第 6 条）：只写 status / reason / exit 三项，
/// reason 来自枚举名或 <see cref="ScheduledTaskResult.Message"/>（exe 路径 + 用户名），
/// 设备令牌从不经过这里 —— 既有 <c>AC1_token_on_disk_is_encrypted_not_plaintext</c> 会把同目录
/// 每个文件都读一遍找令牌明文，所以这条不是"注意一下"，是机械可判定的。</para>
///
/// <para><b>写失败一律吞</b>：目录不可建、文件被占、路径非法……全部返回 false。
/// 日志是观测不是功能（AC3）。</para>
/// </summary>
public sealed class UpdateCheckLog : IUpdateCheckLog
{
    /// <summary>日志文件名（生产常量；测试注入临时路径）。</summary>
    public const string FileName = "update-check.log";

    /// <summary>单文件上限（AC3 的"有界"）。截断按行对齐，保留尾部（最新的记录）。</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>
    /// 单个字段（reason）的最大字符数。它存在的理由是 AC3 的"有界"要退化成砍字节：
    /// <c>schtasks</c> 的报错输出没有长度上限，不截断的话**单行**就可能超过 64 KB，
    /// "按行对齐保尾部"就会失效。
    /// </summary>
    public const int MaxReasonLength = 200;

    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    private const string TruncationSuffix = "...";

    /// <summary>UTF-8 **无 BOM**：与 <c>settings.json</c> 同一套落盘习惯。</summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _filePath;
    private readonly Func<DateTimeOffset> _clock;

    /// <param name="filePath">日志文件的完整路径（测试注入临时目录）。</param>
    /// <param name="clock">时钟（测试注入固定值以便逐字符断言行内容；省略即 <see cref="DateTimeOffset.UtcNow"/>）。</param>
    public UpdateCheckLog(string filePath, Func<DateTimeOffset>? clock = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("日志文件路径不能为空", nameof(filePath));
        }

        _filePath = filePath;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <summary>日志文件路径。</summary>
    public string FilePath => _filePath;

    /// <summary>
    /// 生产装配：<see cref="ClientSettingsStore.DefaultDirectory"/> 下的 <see cref="FileName"/>
    /// （即 <c>%LOCALAPPDATA%\ClubN1MM\update-check.log</c>）。只有组合根该调它。
    /// </summary>
    public static UpdateCheckLog CreateDefault()
        => new(Path.Combine(ClientSettingsStore.DefaultDirectory(), FileName));

    /// <inheritdoc />
    public bool TryAppend(UpdateCycleOutcome outcome, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var reason = outcome.Install is { } install ? install.Reason.ToString() : "-";
        return TryAppendLine(FormatLine(_clock(), outcome.Status.ToString(), reason, exitCode));
    }

    /// <inheritdoc />
    public bool TryAppend(ScheduledTaskResult registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        return TryAppendLine(
            FormatLine(_clock(), registration.Outcome.ToString(), registration.Message, registration.ExitCode));
    }

    /// <summary>
    /// 生成一行（不含行尾）。纯函数：时间、状态、原因、退出码 → 定长前缀 + 单行文本。
    ///
    /// 时间统一折算到 UTC 再格式化：注入的时钟即便带偏移，落盘也永远是 UTC。
    /// </summary>
    public static string FormatLine(DateTimeOffset nowUtc, string status, string reason, int exitCode)
        => string.Concat(
            nowUtc.ToUniversalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture),
            " status=",
            Flatten(status),
            " reason=",
            Flatten(reason),
            " exit=",
            exitCode.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// 追加一行；行尾用 <c>\n</c>（不是 <see cref="Environment.NewLine"/>）。
    /// 这样文件里**不存在 CR** —— 配合 <see cref="Flatten"/>，"一条记录 = 一行"可以逐字节核对。
    /// </summary>
    private bool TryAppendLine(string line)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.AppendAllText(_filePath, line + "\n", Utf8NoBom);
            EnforceBound();
            return true;
        }
        catch (Exception)
        {
            // AC3：写日志失败不得影响任何功能 —— 调用方拿到 false 就够了，绝不外抛。
            return false;
        }
    }

    /// <summary>
    /// 有界：追加后若超过 <see cref="MaxBytes"/>，只保留尾部若干**整行**。
    /// 用"临时文件 + 原子改名"替换（与 <c>ClientSettingsStore.Save</c> 同型），避免截断中途崩溃留下半行。
    /// </summary>
    private void EnforceBound()
    {
        var info = new FileInfo(_filePath);
        if (!info.Exists || info.Length <= MaxBytes)
        {
            return;
        }

        var bytes = File.ReadAllBytes(_filePath);
        var start = FindTailStart(bytes);

        var temporaryPath = _filePath + ".tmp";
        File.WriteAllBytes(temporaryPath, bytes[start..]);
        File.Move(temporaryPath, _filePath, overwrite: true);
    }

    /// <summary>
    /// 找出"尾部保留段"的起始索引：它必须是一行的**行首**，且该段字节数 ≤ <see cref="MaxBytes"/>。
    /// 从后往前按行累计；整份文件都放得下时返回 0。
    /// </summary>
    private static int FindTailStart(byte[] bytes)
    {
        var total = 0;
        var start = bytes.Length;
        var lineEnd = bytes.Length;

        for (var i = bytes.Length - 1; i >= 0; i--)
        {
            if (bytes[i] != (byte)'\n')
            {
                continue;
            }

            var lineStart = i + 1;
            var length = lineEnd - lineStart;
            if (length <= 0)
            {
                // 末尾的空行（例如刚写完的那一行以 \n 收尾）
                lineEnd = lineStart;
                continue;
            }

            if (total + length > MaxBytes)
            {
                break;
            }

            total += length;
            start = lineStart;
            lineEnd = lineStart;
        }

        // 文件头那一段没有前置换行，循环里数不到：若它也放得下，整份保留。
        if (start > 0 && total + start <= MaxBytes)
        {
            return 0;
        }

        // 兜底（正常不可达：单行被 MaxReasonLength 兜住，不会超过 64 KB）：
        // 保尾部字节，宁可放弃行对齐，也不留一份超上限的文件。
        return start < bytes.Length ? start : Math.Max(0, bytes.Length - MaxBytes);
    }

    /// <summary>
    /// 把任意文本压成单行：**连续空白（含 CR/LF/TAB 等控制字符）压成一个空格**、去掉首尾空白、超长截断。
    /// 空文本写 <c>-</c>，保持"四项定长"（与 stdout 的占位符一致）。
    /// </summary>
    /// <remarks>
    /// 压成**一个**空格而不是逐字符替换：<c>\r\n</c> 是一个换行（不是两个），
    /// 而 <c>schtasks</c> 的多行报错常带缩进 —— 逐字符替换会留下成串空格，日志读起来像坏数据。
    /// </remarks>
    private static string Flatten(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "-";
        }

        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;

        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                // 只有前面已经有内容时才记下"这里要一个空格"，避免把前导空白带进来
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        var flattened = builder.ToString();
        if (flattened.Length <= MaxReasonLength)
        {
            return flattened;
        }

        return flattened[..MaxReasonLength] + TruncationSuffix;
    }
}
