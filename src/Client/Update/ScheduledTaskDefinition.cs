using System.Globalization;
using System.Text;

namespace ClubN1MM.Client.Update;

/// <summary>
/// 「本客户端该被哪条计划任务驱动」的纯定义：任务名、运行身份、以及要生成的**计划任务 XML 全文**（T13 AC1/AC2/AC3）。
///
/// 这个类刻意不碰磁盘、不启动进程、不读环境 —— 它是纯函数式的字符串生成器，
/// 因此 AC3 的"当前用户 + 最小权限"可以在测试里逐字符核对。真正落盘和执行在
/// <see cref="ScheduledTaskRegistrar"/> 里，进程出口是 <see cref="IScheduledTaskRunner"/>。
///
/// 三条硬约束写在这里，是因为它们只能靠"生成的配置"来保证：
/// <list type="number">
///   <item><b>运行身份 = 当前登录用户 + <c>InteractiveToken</c></b>：设备令牌是 DPAPI 按用户加密的，
///         换成 SYSTEM/其他账户就解不开 → <c>--check</c> 恒返回 <c>NotEnrolled</c>，自动更新静默失效。</item>
///   <item><b><c>LeastPrivilege</c></b>：只读本机设置 + 下载安装包，不需要管理员；注册"仅当前用户、最小权限"
///         的任务本身也不需要提权（有提权要求就说明方案选错了）。</item>
///   <item><b>两个触发器</b>：登录时（D8 的"启动时检查"）+ 每小时（D8 的"定时检查"）。
///         <c>schtasks</c> 的 <c>/sc</c> 一次只能表达一种调度，所以必须走 XML。</item>
/// </list>
/// </summary>
public sealed class ScheduledTaskDefinition
{
    /// <summary>固定的任务名，便于幂等覆盖（<c>/f</c>）与卸载。<c>ClubN1MM</c> 是任务文件夹。</summary>
    public const string TaskName = @"ClubN1MM\UpdateCheck";

    /// <summary>任务要跑的开关 —— T12 的可判定入口（跑一次周期 → 退出码 0/1/2）。</summary>
    public const string CheckArgument = "--check";

    /// <summary>计划任务 XML 的命名空间（Task Scheduler 1.2 schema）。</summary>
    public const string XmlNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <param name="executablePath">
    /// 任务要启动的 exe。允许为空/不存在 —— "找不到 exe 该怎么报"是
    /// <see cref="ScheduledTaskRegistrar.RegisterAsync"/> 的职责（AC5），这里不提前抛异常。
    /// </param>
    /// <param name="userName">运行身份（<c>DOMAIN\user</c>）。生产由 <see cref="CreateDefault"/> 取当前用户。</param>
    public ScheduledTaskDefinition(string executablePath, string userName)
    {
        ExecutablePath = executablePath ?? throw new ArgumentNullException(nameof(executablePath));
        UserName = userName ?? throw new ArgumentNullException(nameof(userName));
    }

    /// <summary>任务要启动的 exe（生产里就是当前进程自己）。</summary>
    public string ExecutablePath { get; }

    /// <summary>运行身份。**必须是当前登录用户**，否则 DPAPI 解不开设备令牌。</summary>
    public string UserName { get; }

    /// <summary>
    /// 生产定义：当前 exe（<see cref="Environment.ProcessPath"/>）+ 当前用户。
    ///
    /// 用 <see cref="Environment.ProcessPath"/> 而不是 WinForms 的 <c>Application.ExecutablePath</c>：
    /// 命令行分支要跑在 WinForms 初始化之前（不加载 UI 程序集）。注意它指向**宿主 exe**：
    /// 用 apphost 启动就是 <c>ClubN1MM.Client.exe</c>（生产形态）；被 <c>dotnet x.dll</c> 启动时是 dotnet.exe。
    /// 拿不到时返回空路径，由注册器报"找不到 exe"（AC5 的可读失败），而不是在这里崩。
    /// </summary>
    public static ScheduledTaskDefinition CreateDefault()
        => new(Environment.ProcessPath ?? string.Empty, CurrentUserName());

    /// <summary>
    /// 当前登录用户（<c>DOMAIN\user</c>）。用 <see cref="Environment.UserName"/>/<see cref="Environment.UserDomainName"/>
    /// 而不是 <c>WindowsIdentity</c>：本工程零包依赖，这两个是 BCL 里就有的；
    /// 而且进程本来就是以登录用户身份跑的 —— 这正是"交互令牌"的定义。
    /// </summary>
    public static string CurrentUserName()
    {
        var domain = Environment.UserDomainName;
        var user = Environment.UserName;
        return string.IsNullOrWhiteSpace(domain) ? user : domain + "\\" + user;
    }

    /// <summary><c>schtasks /create /xml &lt;file&gt; /tn &lt;name&gt; /f</c> 的参数表（<c>/f</c> = 幂等覆盖）。</summary>
    public IReadOnlyList<string> CreateArguments(string xmlFilePath)
    {
        if (string.IsNullOrWhiteSpace(xmlFilePath))
        {
            throw new ArgumentException("计划任务 XML 路径不能为空", nameof(xmlFilePath));
        }

        return new[] { "/create", "/xml", xmlFilePath, "/tn", TaskName, "/f" };
    }

    /// <summary>查询任务是否存在（卸载前用：没有这个任务也算"目标状态已达"）。</summary>
    public static IReadOnlyList<string> QueryArguments() => new[] { "/query", "/tn", TaskName };

    /// <summary>删除任务（<c>/f</c> = 不再问一次确认，否则会卡在交互提示上）。</summary>
    public static IReadOnlyList<string> DeleteArguments() => new[] { "/delete", "/tn", TaskName, "/f" };

    /// <summary>临时 XML 路径（注册完就删；带 GUID 避免并发注册互踩）。</summary>
    public static string NewTemporaryXmlPath()
        => Path.Combine(Path.GetTempPath(), "ClubN1MM-UpdateCheck-" + Guid.NewGuid().ToString("N") + ".xml");

    /// <summary>
    /// 生成计划任务 XML（纯 ASCII，见 <see cref="Escape"/>）。
    ///
    /// 元素顺序按 Task Scheduler 1.2 的默认导出形态写（base trigger 的元素在前、类型专属元素在后）；
    /// 本机没有 XSD 可做 schema 校验，所以测试只保证**良构 + 内容**，顺序风险见证据 §残留风险。
    /// </summary>
    public string BuildXml()
    {
        // 每小时重复要有个"起点"；用今天 00:05（本地时间）→ 无论当前几点，小时级的重复都处在生效状态。
        var startBoundary = DateTime.Today
            .AddMinutes(5)
            .ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

        var user = Escape(UserName);
        var command = Escape(ExecutablePath);
        var workingDirectory = Escape(Path.GetDirectoryName(ExecutablePath) ?? string.Empty);

        var builder = new StringBuilder(2048);

        // 刻意**不写 XML 声明**（`<?xml ... encoding="..."?>`）。这一条是实测出来的，不是口味：
        // 计划任务 XML 会经过 Task Scheduler 的 XML 解析器，当内容以 UTF-16 字符串（BSTR）形式
        // 送进去时，声明里写 encoding="UTF-8" 会让解析器直接报
        //   (1,40)::ERROR: unable to switch the encoding
        // —— 声明与"实际已解码成 Unicode"的事实冲突。去掉声明后，同样的字节被接受
        // （证据见 .scratch/evidence/T13.md §3：ApproveXML 不经任何改写地被真解析器 ACCEPTED）。
        // XML 规范里声明本来就可选；无 BOM + 纯 ASCII 字节在任何解析器下都落在默认的 UTF-8/ANSI 上。
        builder.Append("<Task version=\"1.2\" xmlns=\"").Append(XmlNamespace).Append("\">").Append("\r\n");

        builder.Append("  <Triggers>").Append("\r\n");
        builder.Append("    <LogonTrigger>").Append("\r\n");
        builder.Append("      <Enabled>true</Enabled>").Append("\r\n");
        builder.Append("      <UserId>").Append(user).Append("</UserId>").Append("\r\n");
        // 登录后等一分钟再跑：不给登录过程添堵（AC2 "失败不阻塞用户登录"）。
        builder.Append("      <Delay>PT1M</Delay>").Append("\r\n");
        builder.Append("    </LogonTrigger>").Append("\r\n");
        builder.Append("    <CalendarTrigger>").Append("\r\n");
        builder.Append("      <Repetition>").Append("\r\n");
        builder.Append("        <Interval>PT1H</Interval>").Append("\r\n");
        builder.Append("        <StopAtDurationEnd>false</StopAtDurationEnd>").Append("\r\n");
        builder.Append("      </Repetition>").Append("\r\n");
        builder.Append("      <StartBoundary>").Append(startBoundary).Append("</StartBoundary>").Append("\r\n");
        builder.Append("      <Enabled>true</Enabled>").Append("\r\n");
        builder.Append("      <ScheduleByDay>").Append("\r\n");
        builder.Append("        <DaysInterval>1</DaysInterval>").Append("\r\n");
        builder.Append("      </ScheduleByDay>").Append("\r\n");
        builder.Append("    </CalendarTrigger>").Append("\r\n");
        builder.Append("  </Triggers>").Append("\r\n");

        builder.Append("  <Principals>").Append("\r\n");
        builder.Append("    <Principal id=\"Author\">").Append("\r\n");
        builder.Append("      <UserId>").Append(user).Append("</UserId>").Append("\r\n");
        builder.Append("      <LogonType>InteractiveToken</LogonType>").Append("\r\n");
        builder.Append("      <RunLevel>LeastPrivilege</RunLevel>").Append("\r\n");
        builder.Append("    </Principal>").Append("\r\n");
        builder.Append("  </Principals>").Append("\r\n");

        builder.Append("  <Settings>").Append("\r\n");
        // 单飞：这一轮还没跑完就不叠下一次。
        builder.Append("    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>").Append("\r\n");
        // 笔记本上用电池也不许静默跳过检查（自动更新的价值就在"别等人来点"）。
        builder.Append("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>").Append("\r\n");
        builder.Append("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>").Append("\r\n");
        builder.Append("    <AllowHardTerminate>true</AllowHardTerminate>").Append("\r\n");
        // AC2 "错过的运行不必补跑"：机器关着错过的那几次，开机后一次性补跑没有意义（下个小时还会再检查）。
        builder.Append("    <StartWhenAvailable>false</StartWhenAvailable>").Append("\r\n");
        builder.Append("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>").Append("\r\n");
        builder.Append("    <IdleSettings>").Append("\r\n");
        builder.Append("      <StopOnIdleEnd>false</StopOnIdleEnd>").Append("\r\n");
        builder.Append("      <RestartOnIdle>false</RestartOnIdle>").Append("\r\n");
        builder.Append("    </IdleSettings>").Append("\r\n");
        builder.Append("    <AllowStartOnDemand>true</AllowStartOnDemand>").Append("\r\n");
        builder.Append("    <Enabled>true</Enabled>").Append("\r\n");
        builder.Append("    <Hidden>false</Hidden>").Append("\r\n");
        builder.Append("    <RunOnlyIfIdle>false</RunOnlyIfIdle>").Append("\r\n");
        builder.Append("    <WakeToRun>false</WakeToRun>").Append("\r\n");
        // 卡住的一次必须有上限（T12 的周期本身是短动作，一小时足够宽裕）。
        builder.Append("    <ExecutionTimeLimit>PT1H</ExecutionTimeLimit>").Append("\r\n");
        builder.Append("    <Priority>7</Priority>").Append("\r\n");
        builder.Append("  </Settings>").Append("\r\n");

        builder.Append("  <Actions Context=\"Author\">").Append("\r\n");
        builder.Append("    <Exec>").Append("\r\n");
        builder.Append("      <Command>").Append(command).Append("</Command>").Append("\r\n");
        builder.Append("      <Arguments>").Append(CheckArgument).Append("</Arguments>").Append("\r\n");
        if (workingDirectory.Length > 0)
        {
            builder.Append("      <WorkingDirectory>").Append(workingDirectory).Append("</WorkingDirectory>").Append("\r\n");
        }

        builder.Append("    </Exec>").Append("\r\n");
        builder.Append("  </Actions>").Append("\r\n");

        builder.Append("</Task>").Append("\r\n");
        return builder.ToString();
    }

    /// <summary>
    /// XML 文本转义，并且**把非 ASCII 字符转成数字字符引用**（<c>&amp;#x4E2D;</c>）：
    /// 这样即便 exe 路径/用户名里有中文，落盘的 XML 仍然是纯 ASCII（AC 口径），
    /// 而解析回来的值不变 —— 纯 ASCII 不是为了好看，是为了绕开 schtasks/PS 的编码坑。
    /// </summary>
    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length);

        foreach (var c in value)
        {
            switch (c)
            {
                case '&': builder.Append("&amp;"); break;
                case '<': builder.Append("&lt;"); break;
                case '>': builder.Append("&gt;"); break;
                case '"': builder.Append("&quot;"); break;
                case '\'': builder.Append("&apos;"); break;
                default:
                    if (c < 0x20 || c > 0x7E)
                    {
                        builder.Append("&#x").Append(((int)c).ToString("X", CultureInfo.InvariantCulture)).Append(';');
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        return builder.ToString();
    }
}
