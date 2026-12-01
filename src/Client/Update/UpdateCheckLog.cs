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
/// 行格式（**一次周期一行**，脚本可 grep；D24 把两项配置/数据标识追加在同一行）：
/// <code>
/// 2026-11-03T09:15:42Z status=Skipped reason=Frozen exit=0 config=applied data=applied
/// </code>
/// <list type="bullet">
///   <item><b>UTC ISO-8601</b>：固定宽度 + 显式 <c>Z</c>，跨时区/跨机器可比较。</item>
///   <item><b>status</b>：<c>--check</c> 行用 <see cref="UpdateCycleStatus"/> 枚举名，
///         注册行用 <see cref="ScheduledTaskOutcome"/> 枚举名（票尾第 6 条的词表，不新造一套）。</item>
///   <item><b>reason</b>：与 stdout 的 <c>reason:</c> 行同义；没有安装结局时写 <c>-</c>。</item>
///   <item><b>exit</b>：<see cref="UpdateCheckRunner.ExitCodeFor"/> 或 <see cref="ScheduledTaskResult.ExitCode"/>。</item>
///   <item><b>config / data</b>（C18 / D24）：配置步与数据步的结局标识，由
///         <see cref="StepName"/> **唯一**产出；没有该步结局（例如注册行）写 <c>-</c>。
///         形状是闭的：纯 ASCII 小写 kebab（或占位符 <c>-</c> / <c>unknown</c>），不含空白；
///         取值来自三个步进结局枚举（见 <see cref="StepName"/>）。</item>
/// </list>
///
/// <para><b>有界</b>：单文件上限 <see cref="MaxBytes"/>（64 KB），超限时从**行首**截断、只保留尾部
/// （按行对齐 —— 宁可少一行，不留半行）。单行长度由 <see cref="MaxReasonLength"/> 兜住，
/// 所以"保尾部"永远能保住最近若干条记录，不会退化成砍字节。</para>
///
/// <para><b>令牌纪律</b>（票尾第 6 条）：只写 status / reason / exit 与两步标识（config / data），
/// 其中 reason 来自枚举名或 <see cref="ScheduledTaskResult.Message"/>（exe 路径 + 用户名），
/// 两步标识来自 <see cref="StepName"/> 的固定词表 —— 都不是自由文本。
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

    /// <summary>
    /// 某个字段"本次没有内容"时的占位符（与 stdout 的 <c>reason: -</c> 同一套习惯）。
    /// 配置/数据两步没用上时（注册行）也写它 —— 行数因此永远是固定的五项。
    /// </summary>
    public const string NotProvided = "-";

    /// <summary>
    /// 步骤标识落到词表之外时的**固定**替代值（C18 AC2）。它不是"兜底文案"，而是值域的一员：
    /// 正因为它固定，日志里出现它就说明"有人往稳定名里塞了自由文本" —— 可 grep、可告警。
    /// </summary>
    public const string UnknownStepName = "unknown";

    /// <summary>步骤标识的长度上限。稳定名是枚举名级别的东西，超长即视为不是稳定名。</summary>
    public const int MaxStepNameLength = 48;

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
        return TryAppendLine(
            FormatLine(
                _clock(),
                outcome.Status.ToString(),
                reason,
                exitCode,
                StepName(outcome.Config?.Status),
                StepName(outcome.Data?.Status)));
    }

    /// <inheritdoc />
    public bool TryAppend(ScheduledTaskResult registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        // 注册行没有配置/数据两步（登记完成时它们还不存在）：写占位符，保持**全文件一种行格式**
        // （D24 的代价说明；与既有 reason 的 `-` 同一套习惯）。
        return TryAppendLine(
            FormatLine(
                _clock(),
                registration.Outcome.ToString(),
                registration.Message,
                registration.ExitCode,
                StepName(stepStatus: null),
                StepName(stepStatus: null)));
    }

    /// <summary>
    /// 生成一行（不含行尾）。纯函数：时间、状态、原因、退出码、两步标识 → 定长前缀 + 单行文本。
    ///
    /// 时间统一折算到 UTC 再格式化：注入的时钟即便带偏移，落盘也永远是 UTC。
    ///
    /// <para><b>D24</b>：既有四项（<c>status</c> / <c>reason</c> / <c>exit</c>，连同时间戳）的**顺序与拼写不变**，
    /// 两步标识<b>追加在行尾</b> —— 追加而不插入，才能让"原有部分逐字不变"可被比对。</para>
    /// </summary>
    /// <param name="configName">配置步入日志的标识（必须由 <see cref="StepName"/> 产出）。</param>
    /// <param name="dataName">数据步入日志的标识（同上）。</param>
    public static string FormatLine(
        DateTimeOffset nowUtc,
        string status,
        string reason,
        int exitCode,
        string configName,
        string dataName)
        => string.Concat(
            nowUtc.ToUniversalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture),
            " status=",
            Flatten(status),
            " reason=",
            Flatten(reason),
            " exit=",
            exitCode.ToString(CultureInfo.InvariantCulture),
            " config=",
            Flatten(configName),
            " data=",
            Flatten(dataName));

    /// <summary>
    /// 配置步 / 数据步写进日志时的标识 —— <b>唯一的产出点</b>（C18 AC2 / D24）。
    ///
    /// <para><b>为什么是"枚举名 → kebab"的机械变换，而不是一张手工对照表</b>：
    /// 两侧一共 19 个稳定名（<see cref="ConfigApplyStatus"/> 7 + <see cref="DataPackageApplyStatus"/> 7 +
    /// <see cref="UpdateStepSkipReason"/> 5），手工表要逐条维护，正是 AC2 禁止的"两处各拼一份"。
    /// 机械变换的完备性由枚举本身保证：将来加了一个结局，标识自动跟着出来。</para>
    ///
    /// <para><b>与 C17 同源</b>：C17 给空数据包定的稳定名 <c>refused-empty-package</c> 本身就是
    /// <see cref="DataPackageApplyStatus.RefusedEmptyPackage"/> 的 kebab 形态，而本变换**幂等** ——
    /// 于是"两条路径"（C17 的例外映射 / 本函数的机械变换）必然给出同一个字符串，不需要第二张表对齐。</para>
    ///
    /// <para>参数是各步的稳定名（<see cref="ConfigStepOutcome.Status"/> / <see cref="DataStepOutcome.Status"/>），
    /// 不是自由文本；<c>null</c> / 空白 = 没有该步结局（注册行），写占位符 <see cref="NotProvided"/>。</para>
    ///
    /// <para><b>形状护栏</b>（AC2 的"值域固定、纯 ASCII、不含空白"要结构性成立）：变换结果必须落在
    /// <c>[a-z0-9-]</c>、不以 <c>-</c> 开头结尾、长度 ≤ <see cref="MaxStepNameLength"/>；
    /// 否则折叠成 <see cref="UnknownStepName"/>。于是**任何**输入都不可能把空格、下划线、
    /// 非 ASCII 字符带进日志 —— 这不是靠 <see cref="Flatten"/> 事后压平得到的观感。</para>
    ///
    /// <para><b>护栏管的是形状，不是枚举词表</b>：一个恰好长得像 kebab 的非枚举文本（例如
    /// <c>custom-thing</c>）会原样通过 —— 它本身已经满足"固定、ASCII、无空白"，落盘是安全的。
    /// <b>取值</b>的完备性（三个步进结局枚举的每个名字都映射成什么）由 <c>UpdateCheckLogTests</c>
    /// 的 <c>AC2_…</c> 逐枚举钉住：新增结局而词表没跟上时，那条用例会红 —— 这就是"词汇表变更
    /// 一次一条、可回溯"的机械保证。</para>
    /// </summary>
    public static string StepName(string? stepStatus)
    {
        if (string.IsNullOrWhiteSpace(stepStatus))
        {
            return NotProvided;
        }

        var builder = new StringBuilder(stepStatus.Length + 4);
        foreach (var c in stepStatus)
        {
            if (char.IsUpper(c))
            {
                if (builder.Length > 0)
                {
                    builder.Append('-');
                }

                builder.Append(char.ToLowerInvariant(c));
                continue;
            }

            builder.Append(c);
        }

        var name = builder.ToString();
        if (name.Length is 0 or > MaxStepNameLength || name[0] == '-' || name[^1] == '-')
        {
            return UnknownStepName;
        }

        return IsLowerKebab(name) ? name : UnknownStepName;
    }

    /// <summary>是否只由 <c>[a-z0-9-]</c> 组成（值域形状的唯一判据）。</summary>
    private static bool IsLowerKebab(string name)
    {
        foreach (var c in name)
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            {
                continue;
            }

            return false;
        }

        return true;
    }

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
    /// 空文本写 <see cref="NotProvided"/>，保持行内字段不塌陷（与 stdout 的占位符一致）。
    /// </summary>
    /// <remarks>
    /// 压成**一个**空格而不是逐字符替换：<c>\r\n</c> 是一个换行（不是两个），
    /// 而 <c>schtasks</c> 的多行报错常带缩进 —— 逐字符替换会留下成串空格，日志读起来像坏数据。
    /// </remarks>
    private static string Flatten(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return NotProvided;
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
