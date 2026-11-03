using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ClubN1MM.Client.Update;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T13：用 Windows 计划任务驱动 <c>--check</c>（D8 的"启动时检查 + 定时检查"两条通道）。
///
/// 这一票最硬的一条不是功能，而是**纪律**：测试里绝不许真注册、真删除本机计划任务。
/// 所以所有用例只有一个出口 —— 注入的 <see cref="IScheduledTaskRunner"/> 假件；
/// 它记录每次调用的文件名与逐参数，**从不启动任何进程**。
/// 另有一条反射用例把这条纪律钉在类型上：注册器的每个构造函数都必须要求注入执行器。
///
/// 断言的对象是"我们生成的东西"：<c>schtasks</c> 的参数表 + 计划任务 XML 全文。
/// </summary>
[TestClass]
public sealed class ScheduledTaskTests
{
    // 计划任务名与当前用户都用**固定样例值**，不读本机真实用户名 —— 断言才可复现。
    private const string TaskName = @"ClubN1MM\UpdateCheck";

    private const string UserName = @"CONTOSO\member";

    private const string XmlNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static readonly XNamespace Ns = XmlNamespace;

    // ---------- 本地上具（只在本文件用） ----------

    /// <summary>一次 schtasks 调用：可执行文件名 + 逐参数。</summary>
    private sealed record SchTasksCall(string FileName, IReadOnlyList<string> Arguments)
    {
        public string Command => Arguments.Count == 0 ? string.Empty : Arguments[0];

        public string ValueAfter(string switchName)
        {
            for (var i = 0; i < Arguments.Count - 1; i++)
            {
                if (string.Equals(Arguments[i], switchName, StringComparison.Ordinal))
                {
                    return Arguments[i + 1];
                }
            }

            return string.Empty;
        }

        public override string ToString() => FileName + " " + string.Join(" ", Arguments);
    }

    /// <summary>
    /// 假 schtasks：唯一的执行出口。它在自己内部记一张任务表，**从不启动进程** ——
    /// 这就是"测试绝不真注册"的机械保证（AC6）。
    /// </summary>
    private sealed class FakeSchTasks : IScheduledTaskRunner
    {
        private readonly Dictionary<string, string> _tasks = new(StringComparer.OrdinalIgnoreCase);

        public List<SchTasksCall> Calls { get; } = new();

        /// <summary>设了就让 <c>/create</c> 返回这个退出码（模拟 schtasks 报错）。</summary>
        public int? CreateExitCode { get; set; }

        /// <summary>设了就让 <c>/delete</c> 返回这个退出码。</summary>
        public int? DeleteExitCode { get; set; }

        /// <summary>失败时吐给调用方的原始输出（可能是本地化非 ASCII）。</summary>
        public string FailureOutput { get; set; } = "ERROR: Access is denied.";

        /// <summary>连进程都起不来（模拟 schtasks.exe 不在）。</summary>
        public bool CannotLaunch { get; set; }

        /// <summary>假任务表里现存几个任务 —— "重复注册不产生第二个任务"的判据。</summary>
        public int TaskCount => _tasks.Count;

        /// <summary><c>/create</c> 时从磁盘读到的 XML 原始字节（证明 XML 真的落过盘）。</summary>
        public byte[]? LastXmlBytes { get; private set; }

        public Task<ScheduledTaskRunResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default)
        {
            var call = new SchTasksCall(fileName, arguments.ToArray());
            Calls.Add(call);

            if (CannotLaunch)
            {
                return Task.FromResult(ScheduledTaskRunResult.LaunchFailed("schtasks.exe 无法启动（假件）"));
            }

            var name = call.ValueAfter("/tn");

            switch (call.Command)
            {
                case "/query":
                    return Task.FromResult(_tasks.ContainsKey(name)
                        ? ScheduledTaskRunResult.Success()
                        : ScheduledTaskRunResult.Completed(1, "ERROR: The system cannot find the file specified."));

                case "/create":
                {
                    if (CreateExitCode is { } createCode)
                    {
                        return Task.FromResult(ScheduledTaskRunResult.Completed(createCode, FailureOutput));
                    }

                    var xmlPath = call.ValueAfter("/xml");
                    LastXmlBytes = File.ReadAllBytes(xmlPath);
                    _tasks[name] = File.ReadAllText(xmlPath);
                    return Task.FromResult(ScheduledTaskRunResult.Success("SUCCESS: The scheduled task was successfully created."));
                }

                case "/delete":
                {
                    if (DeleteExitCode is { } deleteCode)
                    {
                        return Task.FromResult(ScheduledTaskRunResult.Completed(deleteCode, FailureOutput));
                    }

                    return Task.FromResult(_tasks.Remove(name)
                        ? ScheduledTaskRunResult.Success("SUCCESS: The scheduled task was successfully deleted.")
                        : ScheduledTaskRunResult.Completed(1, "ERROR: The system cannot find the file specified."));
                }

                default:
                    return Task.FromResult(ScheduledTaskRunResult.Completed(2, "ERROR: unknown command (fake)"));
            }
        }
    }

    /// <summary>造一个"存在的 exe"占位（注册器注册前会查 File.Exists —— 测试就走真判断）。</summary>
    private static string FakeExe(TempRoot temp)
    {
        var path = temp.Combine("ClubN1MM.Client.exe");
        File.WriteAllText(path, "placeholder; tests never launch it");
        return path;
    }

    private static ScheduledTaskDefinition Definition(TempRoot temp, string? userName = null)
        => new(FakeExe(temp), userName ?? UserName);

    /// <summary>临时 XML 路径也注入 → 断言可复现，且能验证"注册完把临时文件删了"。</summary>
    private static ScheduledTaskRegistrar Registrar(FakeSchTasks fake, TempRoot temp)
        => new(fake, () => temp.Combine("task.xml"));

    private static string[] Lines(string text)
        => text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

    private static void AssertAllAscii(string text, string because)
    {
        foreach (var c in text)
        {
            Assert.IsTrue(c < 128, $"{because}：出现非 ASCII 字符 U+{(int)c:X4}");
        }
    }

    private static XDocument Parse(ScheduledTaskDefinition definition) => XDocument.Parse(definition.BuildXml());

    // ---------- AC1：按"当前 exe + --check"生成并注册，幂等 ----------

    [TestMethod]
    public async Task AC1_register_asks_schtasks_for_a_forced_xml_create_with_the_agreed_task_name()
    {
        using var temp = new TempRoot("t13-register");
        var fake = new FakeSchTasks();
        var definition = Definition(temp);

        var result = await Registrar(fake, temp).RegisterAsync(definition);

        Assert.AreEqual(ScheduledTaskOutcome.Registered, result.Outcome, result.Message);
        Assert.AreEqual(0, result.ExitCode);
        Assert.AreEqual(1, fake.Calls.Count, "注册只该调一次 schtasks");

        var call = fake.Calls[0];
        Assert.AreEqual("schtasks.exe", call.FileName, "走系统自带 schtasks，不自己解析任务库");
        CollectionAssert.AreEqual(
            new[] { "/create", "/xml", temp.Combine("task.xml"), "/tn", TaskName, "/f" },
            call.Arguments.ToArray(),
            "两个触发器只能上 XML（/sc 一次只表达一种调度）；/f 是幂等覆盖的开关");

        Assert.AreEqual(1, fake.TaskCount, "注册后任务库里恰好一条");
    }

    [TestMethod]
    public async Task AC1_registering_twice_leaves_exactly_one_task()
    {
        using var temp = new TempRoot("t13-idempotent");
        var fake = new FakeSchTasks();
        var registrar = Registrar(fake, temp);
        var definition = Definition(temp);

        var first = await registrar.RegisterAsync(definition);
        var second = await registrar.RegisterAsync(definition);

        Assert.AreEqual(0, first.ExitCode, first.Message);
        Assert.AreEqual(0, second.ExitCode, second.Message);
        Assert.AreEqual(2, fake.Calls.Count, "两次注册都真的去创建（靠 /f 覆盖，而不是靠猜）");
        Assert.AreEqual(1, fake.TaskCount, "幂等：重复执行不产生第二个任务");
        Assert.IsTrue(fake.Calls.All(c => c.Arguments.Contains("/f")), "幂等的机械保证就是 /f");
    }

    [TestMethod]
    public async Task AC1_the_temporary_xml_file_does_not_survive_registration()
    {
        using var temp = new TempRoot("t13-tempfile");
        var fake = new FakeSchTasks();
        var xmlPath = temp.Combine("task.xml");

        await Registrar(fake, temp).RegisterAsync(Definition(temp));

        Assert.IsNotNull(fake.LastXmlBytes, "假件在 /create 时确实从磁盘读到了 XML（所以它真落过盘）");
        Assert.IsFalse(File.Exists(xmlPath), "临时 XML 用完必须删（不把任务定义散落在临时目录）");
    }

    [TestMethod]
    public async Task AC1_the_xml_on_disk_is_ascii_bytes_without_a_bom()
    {
        using var temp = new TempRoot("t13-ascii-bytes");
        var fake = new FakeSchTasks();

        await Registrar(fake, temp).RegisterAsync(Definition(temp));

        var bytes = fake.LastXmlBytes!;
        Assert.IsFalse(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "不要 BOM");
        foreach (var b in bytes)
        {
            Assert.IsTrue(b < 0x80, $"XML 必须是纯 ASCII 字节，出现了 0x{b:X2}");
        }
    }

    // ---------- AC2：两个触发器 + 失败不阻塞登录 + 错过不补跑 ----------

    [TestMethod]
    public void AC2_xml_declares_a_logon_trigger_and_an_hourly_calendar_trigger()
    {
        using var temp = new TempRoot("t13-triggers");
        var xml = Parse(Definition(temp));
        var triggers = xml.Root!.Element(Ns + "Triggers");

        Assert.IsNotNull(triggers, "没有 Triggers 的任务只有一个触发时机");

        var logon = triggers.Element(Ns + "LogonTrigger");
        Assert.IsNotNull(logon, "AC2：登录时触发（D8 的『启动时检查』）");
        Assert.AreEqual("true", logon.Element(Ns + "Enabled")!.Value);
        Assert.AreEqual(UserName, logon.Element(Ns + "UserId")!.Value, "触发器也只认当前用户");
        Assert.IsNotNull(logon.Element(Ns + "Delay"), "登录后等一会儿再跑：不给登录过程添堵");

        var calendar = triggers.Element(Ns + "CalendarTrigger");
        Assert.IsNotNull(calendar, "AC2：定时触发（D8 的『定时检查』）");
        Assert.AreEqual("PT1H", calendar.Element(Ns + "Repetition")!.Element(Ns + "Interval")!.Value, "每小时一次");
        Assert.IsNotNull(calendar.Element(Ns + "ScheduleByDay"), "有日界，重复才不会悬空");

        // StartBoundary 是 taskSchedulerSchema 的**必需元素**：只写 Repetition 的 CalendarTrigger 会被拒绝，
        // 而"被拒绝"这条本机测不出来（禁止真注册），所以只能在这里钉住。
        var startBoundary = calendar.Element(Ns + "StartBoundary");
        Assert.IsNotNull(startBoundary, "CalendarTrigger 必须有 StartBoundary（schema 必需元素，漏了 schtasks 会拒收整份 XML）");
        Assert.IsTrue(
            DateTime.TryParse(startBoundary.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            $"StartBoundary 必须是可解析的时间，实际是 '{startBoundary.Value}'");
    }

    [TestMethod]
    public void AC2_settings_do_not_replay_missed_runs_and_do_not_pile_up()
    {
        using var temp = new TempRoot("t13-settings");
        var settings = Parse(Definition(temp)).Root!.Element(Ns + "Settings");

        Assert.IsNotNull(settings);
        Assert.AreEqual("false", settings.Element(Ns + "StartWhenAvailable")!.Value,
            "AC2『错过的运行不必补跑』：StartWhenAvailable=false 就是它的机械形态");
        Assert.AreEqual("IgnoreNew", settings.Element(Ns + "MultipleInstancesPolicy")!.Value,
            "这次还没跑完就别叠下一次（本来就有单飞闸门，任务层也不许排队）");

        // 笔记本场景：不许因为"在用电池"就静默跳过检查。
        // 这两个开关的 schema **默认值是 true** —— 不显式写 false，笔记本用电池时任务根本不会跑，
        // 而且不报任何错（自动更新静默失效）。所以这里不是"多写两句"，是防退化。
        Assert.AreEqual("false", settings.Element(Ns + "DisallowStartIfOnBatteries")!.Value,
            "schema 默认是 true：不显式关掉，笔记本用电池时任务不会跑");
        Assert.AreEqual("false", settings.Element(Ns + "StopIfGoingOnBatteries")!.Value,
            "同上：切到电池就停会让检查在半路消失");
        Assert.IsNotNull(settings.Element(Ns + "ExecutionTimeLimit"), "卡住的一次必须有上限，不能永远挂在那");
    }

    [TestMethod]
    public void AC2_no_boot_trigger_anywhere()
    {
        using var temp = new TempRoot("t13-no-boot");
        var xml = Parse(Definition(temp));

        // 票面只允许"登录时 + 每小时"。开机触发是另一种驱动模型（D8 已否）。
        Assert.IsNull(xml.Descendants(Ns + "BootTrigger").FirstOrDefault(), "不要 BootTrigger");
    }

    // ---------- AC3：当前交互用户 + 最小权限 ----------

    [TestMethod]
    public void AC3_xml_pins_the_current_user_with_interactive_token_and_least_privilege()
    {
        using var temp = new TempRoot("t13-principal");
        var xml = Parse(Definition(temp));
        var principal = xml.Root!.Element(Ns + "Principals")!.Element(Ns + "Principal");

        Assert.IsNotNull(principal);
        Assert.AreEqual("Author", principal.Attribute("id")!.Value, "Actions 的 Context 要能对上这个 id");
        Assert.AreEqual(UserName, principal.Element(Ns + "UserId")!.Value, "运行身份 = 当前登录用户（DPAPI 才能解密令牌）");
        Assert.AreEqual("InteractiveToken", principal.Element(Ns + "LogonType")!.Value, "用交互令牌，不存密码");
        Assert.AreEqual("LeastPrivilege", principal.Element(Ns + "RunLevel")!.Value, "最小权限，不要管理员");
    }

    [TestMethod]
    public void AC3_xml_never_names_a_system_account_or_elevation()
    {
        using var temp = new TempRoot("t13-accounts");
        var definition = Definition(temp);
        var xml = definition.BuildXml();

        foreach (var forbidden in new[]
                 {
                     "HighestAvailable",
                     "S-1-5-18",
                     "LocalSystem",
                     "SYSTEM",
                     "InteractiveTokenOrPassword",
                     "Password",
                 })
        {
            Assert.IsFalse(
                xml.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                $"XML 里不许出现 {forbidden}（换用户上下文会让 DPAPI 解不开令牌）");
        }

        // 唯一身份就是当前用户：UserId 出现两次（触发器 + 主体），值必须同一个
        var users = Parse(definition).Descendants(Ns + "UserId").Select(e => e.Value).Distinct().ToArray();
        CollectionAssert.AreEqual(new[] { UserName }, users, "整份配置只认一个身份");
    }

    [TestMethod]
    public void AC3_the_actions_run_the_current_executable_with_the_check_switch()
    {
        using var temp = new TempRoot("t13-action");
        var exe = FakeExe(temp);
        var definition = new ScheduledTaskDefinition(exe, UserName);
        var xml = Parse(definition);
        var exec = xml.Root!.Element(Ns + "Actions")!.Element(Ns + "Exec");

        Assert.IsNotNull(exec);
        Assert.AreEqual("Author", xml.Root.Element(Ns + "Actions")!.Attribute("Context")!.Value,
            "Actions 跑在 Author 主体下");
        Assert.AreEqual(exe, exec.Element(Ns + "Command")!.Value, "就是当前 exe 自己");
        Assert.AreEqual("--check", exec.Element(Ns + "Arguments")!.Value, "跑 T12 的可判定入口");
    }

    [TestMethod]
    public void AC3_the_whole_xml_is_ascii_and_well_formed()
    {
        using var temp = new TempRoot("t13-wellformed");
        var definition = Definition(temp);
        var xml = definition.BuildXml();

        // 良构性：直接交给 XML 解析器（schema 校验靠 .scratch/evidence/T13.md §3 的 COM 校验）
        Assert.IsNotNull(Parse(definition).Root);
        AssertAllAscii(xml, "计划任务 XML 必须是纯 ASCII（票面口径）");
        Assert.IsFalse(xml.StartsWith("<?xml", StringComparison.Ordinal),
            "不写 XML 声明：声明 encoding=\"UTF-8\" 会被 Task Scheduler 的解析器在 UTF-16 通道上报 " +
            "'unable to switch the encoding'（本票实测，见证据 §3）");

        // 机械证据：把生成物原样打到测试输出（证据文件里会抄一份）
        Console.WriteLine("=== T13 generated scheduled task XML (verbatim) ===");
        Console.WriteLine(xml);
    }

    [TestMethod]
    public void AC3_xml_escaping_survives_paths_with_special_characters()
    {
        using var temp = new TempRoot("t13-escape");
        var definition = new ScheduledTaskDefinition(@"C:\Program Files (x86)\Club & N1MM\ClubN1MM.Client.exe", UserName);

        var xml = Parse(definition);
        var command = xml.Root!.Element(Ns + "Actions")!.Element(Ns + "Exec")!.Element(Ns + "Command")!.Value;

        Assert.AreEqual(@"C:\Program Files (x86)\Club & N1MM\ClubN1MM.Client.exe", command,
            "路径里的 & 必须被转义，解析回来还是原文");
    }

    // ---------- AC5：失败要响 ----------

    [TestMethod]
    public async Task AC5_a_missing_executable_fails_loudly_and_never_calls_schtasks()
    {
        using var temp = new TempRoot("t13-missing-exe");
        var fake = new FakeSchTasks();
        var definition = new ScheduledTaskDefinition(temp.Combine("nope.exe"), UserName);

        var result = await Registrar(fake, temp).RegisterAsync(definition);

        Assert.AreEqual(ScheduledTaskOutcome.RegisterFailed, result.Outcome);
        Assert.AreEqual(1, result.ExitCode, "失败不许报成 0");
        StringAssert.Contains(result.Message, "nope.exe", "原因要指得出缺哪个文件");
        Assert.AreEqual(0, fake.Calls.Count, "exe 都不存在就别去惊动 schtasks");
    }

    [TestMethod]
    public async Task AC5_a_nonzero_schtasks_exit_is_a_failure_with_the_原因_kept()
    {
        using var temp = new TempRoot("t13-create-fail");
        var fake = new FakeSchTasks { CreateExitCode = 1, FailureOutput = "ERROR: Access is denied." };

        var result = await Registrar(fake, temp).RegisterAsync(Definition(temp));

        Assert.AreEqual(ScheduledTaskOutcome.RegisterFailed, result.Outcome);
        Assert.AreEqual(1, result.ExitCode);
        StringAssert.Contains(result.Message, "Access is denied", "把 schtasks 的原话带出来，别吞");
        StringAssert.Contains(result.Message, "1", "退出码也要在原因里");
    }

    [TestMethod]
    public async Task AC5_a_launch_failure_is_not_a_success()
    {
        using var temp = new TempRoot("t13-launch-fail");
        var fake = new FakeSchTasks { CannotLaunch = true };

        var result = await Registrar(fake, temp).RegisterAsync(Definition(temp));

        Assert.AreEqual(ScheduledTaskOutcome.RegisterFailed, result.Outcome);
        Assert.AreEqual(1, result.ExitCode);
        StringAssert.Contains(result.Message, "schtasks", "说不出原因也算失败（不许静默吞成成功）");
    }

    // ---------- AC4：卸载幂等 + "原本就没有"与"已移除"要能区分 ----------

    [TestMethod]
    public async Task AC4_unregister_when_absent_reports_not_registered_and_still_returns_0()
    {
        using var temp = new TempRoot("t13-unregister-absent");
        var fake = new FakeSchTasks();

        var result = await Registrar(fake, temp).UnregisterAsync();

        Assert.AreEqual(ScheduledTaskOutcome.NotRegistered, result.Outcome);
        Assert.AreEqual(0, result.ExitCode, "目标状态已达 → 0");
        Assert.AreEqual(1, fake.Calls.Count, "先查一次再决定删不删");
        Assert.AreEqual("/query", fake.Calls[0].Command);
        Assert.AreEqual(TaskName, fake.Calls[0].ValueAfter("/tn"));
    }

    [TestMethod]
    public async Task AC4_unregister_after_register_removes_the_task()
    {
        using var temp = new TempRoot("t13-unregister");
        var fake = new FakeSchTasks();
        var registrar = Registrar(fake, temp);
        var definition = Definition(temp);

        await registrar.RegisterAsync(definition);
        var result = await registrar.UnregisterAsync();

        Assert.AreEqual(ScheduledTaskOutcome.Removed, result.Outcome);
        Assert.AreEqual(0, result.ExitCode);
        Assert.AreEqual(0, fake.TaskCount, "任务真的被移除了（在假件里）");
        Assert.AreEqual("/delete", fake.Calls[^1].Command);
        Assert.IsTrue(fake.Calls[^1].Arguments.Contains("/f"), "删除也要非交互（/f），否则会卡在确认提示");
    }

    [TestMethod]
    public async Task AC4_unregister_twice_says_removed_then_not_registered_both_at_zero()
    {
        using var temp = new TempRoot("t13-unregister-twice");
        var fake = new FakeSchTasks();
        var registrar = Registrar(fake, temp);

        await registrar.RegisterAsync(Definition(temp));
        var first = await registrar.UnregisterAsync();
        var second = await registrar.UnregisterAsync();

        Assert.AreEqual(ScheduledTaskOutcome.Removed, first.Outcome);
        Assert.AreEqual(ScheduledTaskOutcome.NotRegistered, second.Outcome);
        Assert.AreEqual(0, first.ExitCode);
        Assert.AreEqual(0, second.ExitCode);
    }

    [TestMethod]
    public async Task AC4_unregister_failure_returns_1()
    {
        using var temp = new TempRoot("t13-unregister-fail");
        var fake = new FakeSchTasks { DeleteExitCode = 5 };
        var registrar = Registrar(fake, temp);

        await registrar.RegisterAsync(Definition(temp));
        var result = await registrar.UnregisterAsync();

        Assert.AreEqual(ScheduledTaskOutcome.UnregisterFailed, result.Outcome);
        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual(1, fake.TaskCount, "删失败就得说删失败，不能假装删掉了");
    }

    // ---------- AC4：命令行开关（精确匹配、ASCII 状态行、退出码） ----------

    [TestMethod]
    public void AC4_only_the_exact_switches_request_the_command_line_branch()
    {
        Assert.IsTrue(ScheduledTaskCommandRunner.IsRequested(new[] { "--register-task" }));
        Assert.IsTrue(ScheduledTaskCommandRunner.IsRequested(new[] { "--unregister-task" }));
        Assert.IsTrue(ScheduledTaskCommandRunner.IsRequested(new[] { "无关参数", "--register-task" }), "位置无关");
        Assert.IsFalse(ScheduledTaskCommandRunner.IsRequested(Array.Empty<string>()));
        Assert.IsFalse(ScheduledTaskCommandRunner.IsRequested(null));
        Assert.IsFalse(ScheduledTaskCommandRunner.IsRequested(new[] { "--register-taskx" }), "前缀不算");
        Assert.IsFalse(ScheduledTaskCommandRunner.IsRequested(new[] { "register-task" }));
        Assert.IsFalse(ScheduledTaskCommandRunner.IsRequested(new[] { "--REGISTER-TASK" }), "精确匹配，不放宽大小写");

        // 三条命令行分支互不串味
        Assert.IsFalse(UpdateCheckRunner.IsRequested(new[] { "--register-task" }));
        Assert.IsFalse(UpdateCheckRunner.IsRequested(new[] { "--unregister-task" }));
        Assert.IsFalse(ScheduledTaskCommandRunner.IsRequested(new[] { "--check" }));
    }

    [TestMethod]
    public async Task AC4_register_cli_prints_three_ascii_status_lines_and_returns_0()
    {
        using var temp = new TempRoot("t13-cli-register");
        var fake = new FakeSchTasks();
        var definition = Definition(temp);
        using var writer = new StringWriter();

        var exit = await ScheduledTaskCommandRunner.RunAsync(
            new[] { "--register-task" }, Registrar(fake, temp), definition, writer);

        var text = writer.ToString();
        Assert.AreEqual(0, exit, text);
        AssertAllAscii(text, "成功状态行必须是 ASCII");
        StringAssert.Contains(text, "status: Registered");
        StringAssert.Contains(text, "task: ClubN1MM\\UpdateCheck");
        StringAssert.Contains(text, "message:");

        var lines = Lines(text);
        Assert.AreEqual(3, lines.Length, "定长三行（status/task/message），脚本好 grep");
    }

    [TestMethod]
    public async Task AC4_unregister_cli_distinguishes_removed_from_not_registered()
    {
        using var temp = new TempRoot("t13-cli-unregister");
        var fake = new FakeSchTasks();
        var registrar = Registrar(fake, temp);
        var definition = Definition(temp);

        await ScheduledTaskCommandRunner.RunAsync(new[] { "--register-task" }, registrar, definition, new StringWriter());

        using var removedWriter = new StringWriter();
        var removedExit = await ScheduledTaskCommandRunner.RunAsync(
            new[] { "--unregister-task" }, registrar, definition, removedWriter);

        using var absentWriter = new StringWriter();
        var absentExit = await ScheduledTaskCommandRunner.RunAsync(
            new[] { "--unregister-task" }, registrar, definition, absentWriter);

        Assert.AreEqual(0, removedExit);
        Assert.AreEqual(0, absentExit, "已经没了也算目标状态达成");
        StringAssert.Contains(removedWriter.ToString(), "status: Removed");
        StringAssert.Contains(absentWriter.ToString(), "status: NotRegistered");
        AssertAllAscii(removedWriter.ToString(), "卸载状态行必须 ASCII");
        AssertAllAscii(absentWriter.ToString(), "卸载状态行必须 ASCII");
    }

    [TestMethod]
    public async Task AC5_register_cli_failure_returns_1_and_keeps_the_output_ascii()
    {
        using var temp = new TempRoot("t13-cli-fail");
        // 故意让 schtasks 吐本地化（非 ASCII）错误：CLI 的状态行仍必须是 ASCII
        var fake = new FakeSchTasks { CreateExitCode = 1, FailureOutput = "错误: 拒绝访问。" };
        using var writer = new StringWriter();

        var exit = await ScheduledTaskCommandRunner.RunAsync(
            new[] { "--register-task" }, Registrar(fake, temp), Definition(temp), writer);

        var text = writer.ToString();
        Assert.AreEqual(1, exit, text);
        StringAssert.Contains(text, "status: RegisterFailed");
        AssertAllAscii(text, "即使 schtasks 吐中文，整份输出也必须是 ASCII");
        StringAssert.Contains(text, @"\u62D2\u7EDD\u8BBF\u95EE", "中文原因转为 \\uXXXX 转义：纯 ASCII 但不丢信息（拒绝访问）");
    }

    [TestMethod]
    public async Task AC4_both_switches_at_once_is_a_conflict_not_a_silent_win()
    {
        using var temp = new TempRoot("t13-cli-conflict");
        var fake = new FakeSchTasks();
        using var writer = new StringWriter();

        var exit = await ScheduledTaskCommandRunner.RunAsync(
            new[] { "--register-task", "--unregister-task" },
            Registrar(fake, temp),
            Definition(temp),
            writer);

        Assert.AreEqual(1, exit, "两个开关互相矛盾：不许挑一个默默执行");
        StringAssert.Contains(writer.ToString(), "status: ConflictingCommand");
        Assert.AreEqual(0, fake.Calls.Count, "冲突时一次 schtasks 都不该调");
    }

    // ---------- AC6：测试绝不真注册（把纪律钉在类型上） ----------

    [TestMethod]
    public void AC6_the_registrar_cannot_be_built_without_an_injected_runner()
    {
        var constructors = typeof(ScheduledTaskRegistrar).GetConstructors();
        Assert.IsTrue(constructors.Length > 0, "至少要有一个构造函数");

        foreach (var constructor in constructors)
        {
            Assert.IsTrue(
                constructor.GetParameters().Any(p => typeof(IScheduledTaskRunner).IsAssignableFrom(p.ParameterType)),
                "每个构造函数都必须注入执行器 —— 否则测试里一次疏忽就可能真注册本机任务（AC6）");
        }
    }
}
