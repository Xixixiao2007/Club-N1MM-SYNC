using System.Reflection;
using System.Text.Json;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Enrollment;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Update;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T15 AC1/AC2/AC4/AC6：enroll 成功路径上自动注册那条计划任务（复用 T13 的注册器）。
///
/// 这里的假件只有两个出口：
/// <list type="bullet">
///   <item><see cref="LoopbackHttpServer"/>：真的 HTTP 对端（与既有用例同型）；</item>
///   <item><see cref="FakeSchtasks"/>：<see cref="IScheduledTaskRunner"/> 的唯一出口 ——
///         它永不启动进程，所以**测试绝不真注册本机计划任务**（AC6）。</item>
/// </list>
/// 注册器本体（<see cref="ScheduledTaskRegistrar"/>）是真的：写真临时 XML、走真 `File.Exists` 判断，
/// 只把进程出口换成假件 —— 与被测行为最接近、又不碰任务库。
/// </summary>
[TestClass]
public sealed class AutoRegisterTests
{
    private const string IssuedToken = "tok_Zx8Cv7Bn6Mm5Lk4Jh3Gf2Dd1Ss0Aa";
    private const string InviteCode = "INV-1A2B-3C4D";
    private const string UserName = @"CONTOSO\member";
    private const string TaskName = @"ClubN1MM\UpdateCheck";

    // ---------- 本地小工具（只在本文件用） ----------

    private static ClientSettingsStore NewStore(TempRoot temp)
        => new(new DpapiTokenProtector(), Path.Combine(temp.Root, "ClubN1MM"));

    private static string EnrollResponseJson(Guid deviceId)
        => JsonSerializer.Serialize(new EnrollResponse(deviceId, IssuedToken, DeviceRole.Member, true), ClubJson.Options);

    /// <summary>真探测器的替身：固定返回"已安装 1.0.11469"（本票不测版本检测）。</summary>
    private static InstalledVersionProbe FixedProbe()
        => new(new IInstalledVersionReader[] { new FixedReader(N1mmVersion.Parse("1.0.11469")) });

    private sealed class FixedReader : IInstalledVersionReader
    {
        private readonly N1mmVersion _version;

        public FixedReader(N1mmVersion version) => _version = version;

        public string SourceName => "固定版本源";

        public bool TryRead(out N1mmVersion version, out string diagnostic)
        {
            version = _version;
            diagnostic = "ok";
            return true;
        }
    }

    /// <summary>注册器注册前会查 <see cref="File.Exists"/>：造一个真占位文件（从不启动它）。</summary>
    private static string FakeExe(TempRoot temp)
    {
        var path = temp.Combine("ClubN1MM.Client.exe");
        File.WriteAllText(path, "placeholder; tests never launch it");
        return path;
    }

    private static ScheduledTaskDefinition Definition(TempRoot temp, string? executablePath = null)
        => new(executablePath ?? FakeExe(temp), UserName);

    private static ScheduledTaskRegistrar Registrar(FakeSchtasks fake, TempRoot temp)
        => new(fake, () => temp.Combine("task.xml"));

    private static UpdateCheckLog LogFor(ClientSettingsStore store)
        => new(
            Path.Combine(store.DirectoryPath, UpdateCheckLog.FileName),
            () => new DateTimeOffset(2026, 11, 3, 9, 15, 42, TimeSpan.Zero));

    /// <summary>
    /// 假 `schtasks`：AC6 的唯一执行出口。它只在自己的内存里记一张任务表 ——
    /// **从不启动任何进程、从不碰本机任务库**。
    /// </summary>
    private sealed class FakeSchtasks : IScheduledTaskRunner
    {
        private readonly HashSet<string> _tasks = new(StringComparer.OrdinalIgnoreCase);

        public List<string[]> Calls { get; } = new();

        /// <summary>设了就让 <c>/create</c> 返回这个退出码（模拟 schtasks 报错）。</summary>
        public int? CreateExitCode { get; set; }

        /// <summary>设了就让每次调用都抛这个异常（模拟"注册器跑了但炸了"）。</summary>
        public Exception? ThrowOnCall { get; set; }

        public string FailureOutput { get; set; } = "ERROR: Access is denied.";

        /// <summary>假任务表里的任务数 —— "重复注册不产生第二个任务"的判据。</summary>
        public int TaskCount => _tasks.Count;

        public Task<ScheduledTaskRunResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(arguments.ToArray());

            if (ThrowOnCall is { } boom)
            {
                throw boom;
            }

            var command = arguments.Count > 0 ? arguments[0] : string.Empty;
            var name = ValueAfter(arguments, "/tn");

            switch (command)
            {
                case "/create":
                    if (CreateExitCode is { } code)
                    {
                        return Task.FromResult(ScheduledTaskRunResult.Completed(code, FailureOutput));
                    }

                    _tasks.Add(name);
                    return Task.FromResult(ScheduledTaskRunResult.Success("SUCCESS: The scheduled task was successfully created."));

                case "/query":
                    return Task.FromResult(_tasks.Contains(name)
                        ? ScheduledTaskRunResult.Success()
                        : ScheduledTaskRunResult.Completed(1, "ERROR: The system cannot find the file specified."));

                default:
                    return Task.FromResult(ScheduledTaskRunResult.Completed(2, "ERROR: unknown command (fake)"));
            }
        }

        private static string ValueAfter(IReadOnlyList<string> arguments, string switchName)
        {
            for (var i = 0; i < arguments.Count - 1; i++)
            {
                if (string.Equals(arguments[i], switchName, StringComparison.Ordinal))
                {
                    return arguments[i + 1];
                }
            }

            return string.Empty;
        }
    }

    // ---------- AC1 / AC4：enroll 成功路径上注册，且幂等 ----------

    [TestMethod]
    public async Task AC1_enroll_success_registers_the_scheduled_task_exactly_once()
    {
        using var temp = new TempRoot("t15-register-once");
        var deviceId = Guid.NewGuid();
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EnrollResponseJson(deviceId)));
        var store = NewStore(temp);
        var fake = new FakeSchtasks();
        var service = new EnrollmentService(
            store,
            FixedProbe(),
            () => "PC",
            taskRegistrar: Registrar(fake, temp),
            taskDefinition: Definition(temp));

        var outcome = await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        // ① 恰好一次注册动作，且就是 T13 的 `schtasks /create /xml ... /tn ClubN1MM\UpdateCheck /f`
        Assert.AreEqual(1, fake.Calls.Count, "enroll 成功 → 恰好一次注册动作（AC1/AC4）");
        CollectionAssert.AreEqual(
            new[] { "/create", "/xml", temp.Combine("task.xml"), "/tn", TaskName, "/f" },
            fake.Calls[0],
            "复用 T13 的注册器：/f 是幂等覆盖的机械保证，不是猜");
        Assert.AreEqual(1, fake.TaskCount, "注册后（假）任务库恰好一条");

        // ② 结局进 outcome（AC2 的"一条可读消息"）
        Assert.IsNotNull(outcome.TaskRegistration, "enroll 成功时必须带上注册结论");
        Assert.AreEqual(ScheduledTaskOutcome.Registered, outcome.TaskRegistration!.Outcome);
        Assert.AreEqual(0, outcome.TaskRegistration.ExitCode, "注册成功 → 0");
        Assert.IsFalse(
            string.IsNullOrWhiteSpace(outcome.TaskRegistration.Message),
            "注册结局必须带可读原因（不许空消息）");

        // ③ enroll 本身一字不变：身份与令牌照旧落盘
        Assert.AreEqual(deviceId, store.Load()!.DeviceId);
        Assert.AreEqual(IssuedToken, store.LoadDeviceToken());
    }

    [TestMethod]
    public async Task AC4_re_enrolling_registers_again_but_leaves_exactly_one_task()
    {
        using var temp = new TempRoot("t15-register-twice");
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore(temp);
        var fake = new FakeSchtasks();
        var service = new EnrollmentService(
            store,
            FixedProbe(),
            () => "PC",
            taskRegistrar: Registrar(fake, temp),
            taskDefinition: Definition(temp));

        await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);
        await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        // 每次 enroll 都真的去注册（不做"已注册就跳过"的前置查询），
        // 但假任务库里始终只有一条 —— 这正是 T13 的 /f 覆盖语义。
        Assert.AreEqual(2, fake.Calls.Count, "两次 enroll → 两次注册动作（AC4 的调用语义）");
        Assert.AreEqual(1, fake.TaskCount, "幂等：重复注册不产生第二个任务");
        Assert.IsTrue(fake.Calls.All(call => call.Contains("/f")), "幂等的机械保证就是 /f");
        Assert.IsTrue(fake.Calls.All(call => call[0] == "/create"), "没有额外的 /query 前置查询");
    }

    // ---------- AC2：注册失败不拖累 enroll，但必须可见 ----------

    [TestMethod]
    public async Task AC2_a_failed_registration_does_not_fail_enroll()
    {
        using var temp = new TempRoot("t15-register-fail");
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore(temp);
        var fake = new FakeSchtasks { CreateExitCode = 1, FailureOutput = "ERROR: Access is denied." };
        var service = new EnrollmentService(
            store,
            FixedProbe(),
            () => "PC",
            taskRegistrar: Registrar(fake, temp),
            taskDefinition: Definition(temp));

        // 关键：这一次调用不许抛（用户的头等目标是加入俱乐部）
        var outcome = await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        Assert.IsTrue(store.Exists, "enroll 已成功：身份必须留在盘上");
        Assert.AreEqual(IssuedToken, store.LoadDeviceToken(), "令牌照样可用");
        Assert.IsNotNull(outcome.TaskRegistration);
        Assert.AreEqual(ScheduledTaskOutcome.RegisterFailed, outcome.TaskRegistration!.Outcome);
        Assert.AreEqual(1, outcome.TaskRegistration.ExitCode, "失败不许报成 0");
        StringAssert.Contains(
            outcome.TaskRegistration.Message,
            "Access is denied",
            "把 schtasks 的原话带出来：失败必须可见，不许静默吞");
    }

    [TestMethod]
    public async Task AC2_a_missing_executable_is_reported_without_failing_enroll()
    {
        using var temp = new TempRoot("t15-register-missing-exe");
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore(temp);
        var fake = new FakeSchtasks();
        var service = new EnrollmentService(
            store,
            FixedProbe(),
            () => "PC",
            taskRegistrar: Registrar(fake, temp),
            taskDefinition: Definition(temp, temp.Combine("nope.exe")));

        var outcome = await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        Assert.IsTrue(store.Exists, "注册失败不得让 enroll 失败");
        Assert.AreEqual(0, fake.Calls.Count, "exe 都不存在就别去惊动 schtasks");
        Assert.AreEqual(ScheduledTaskOutcome.RegisterFailed, outcome.TaskRegistration!.Outcome);
        StringAssert.Contains(
            outcome.TaskRegistration.Message,
            "nope.exe",
            "原因要指得出缺哪个文件（可读消息）");
    }

    [TestMethod]
    public async Task AC2_a_throwing_registrar_does_not_fail_enroll()
    {
        using var temp = new TempRoot("t15-register-throws");
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore(temp);
        var fake = new FakeSchtasks { ThrowOnCall = new InvalidOperationException("模拟：注册器内部 bug") };
        var service = new EnrollmentService(
            store,
            FixedProbe(),
            () => "PC",
            taskRegistrar: Registrar(fake, temp),
            taskDefinition: Definition(temp));

        var outcome = await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        Assert.IsTrue(store.Exists, "注册抛异常也不得让 enroll 失败（整段 try/catch）");
        Assert.AreEqual(ScheduledTaskOutcome.RegisterFailed, outcome.TaskRegistration!.Outcome);
        StringAssert.Contains(
            outcome.TaskRegistration.Message,
            "InvalidOperationException",
            "R2：异常类型名必须在 message 里 —— 运维要能认出是取消/bug 而不是 schtasks 拒绝");
    }

    // ---------- AC2：enroll 失败路径上什么都不注册、什么都不落 ----------

    [TestMethod]
    public async Task AC2_enroll_failure_never_registers_and_never_writes_the_log()
    {
        using var temp = new TempRoot("t15-enroll-fail");
        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Status(401, """{"error":"邀请码无效"}"""));
        var store = NewStore(temp);
        var fake = new FakeSchtasks();
        var log = LogFor(store);
        var service = new EnrollmentService(
            store,
            FixedProbe(),
            () => "PC",
            taskRegistrar: Registrar(fake, temp),
            taskDefinition: Definition(temp),
            log: log);

        await Assert.ThrowsExceptionAsync<ApiException>(
            () => service.EnrollAsync(server.BaseAddress.ToString(), "WRONG-CODE"));

        Assert.AreEqual(0, fake.Calls.Count, "enroll 失败 → 一次注册都不许有");
        Assert.IsFalse(store.Exists, "enroll 失败不得留下半份配置");
        Assert.IsFalse(File.Exists(log.FilePath), "失败路径不落日志行（没发生的事不记账）");
    }

    [TestMethod]
    public async Task AC2_registration_outcome_is_logged_without_the_device_token()
    {
        using var temp = new TempRoot("t15-register-log");
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore(temp);
        var fake = new FakeSchtasks();
        var log = LogFor(store); // 刻意与 settings.json 同目录：既有 AC1 用例正是扫这个目录
        var service = new EnrollmentService(
            store,
            FixedProbe(),
            () => "PC",
            taskRegistrar: Registrar(fake, temp),
            taskDefinition: Definition(temp),
            log: log);

        await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        // ① 注册结论真的落盘了（AC2 的"写进日志"）
        Assert.IsTrue(File.Exists(log.FilePath), "注册结局必须写进 update-check.log");
        StringAssert.Contains(File.ReadAllText(log.FilePath), "status=Registered");

        // ② 同目录每个文件都不得出现令牌明文（既有 AC1 用例会这样判，这里钉住不引入新泄漏面）
        foreach (var file in Directory.GetFiles(store.DirectoryPath, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.IsFalse(
                text.Contains(IssuedToken, StringComparison.Ordinal),
                $"{Path.GetFileName(file)} 里出现了令牌明文");
        }
    }

    // ---------- AC6（票尾第 7 条）：CreateDefault 真的接线了；半接线是构造期错误 ----------

    [TestMethod]
    public void AC6_create_default_wires_the_real_registrar_and_log()
    {
        using var temp = new TempRoot("t15-create-default");
        var service = EnrollmentService.CreateDefault(NewStore(temp));

        // 按**类型**找私有字段（不依赖字段名，改名不会误伤）。
        // 构造 CreateDefault 不会启动任何进程：真 schtasks 只在 RegisterAsync 里才被调用（测试不调它）。
        var fields = typeof(EnrollmentService).GetFields(BindingFlags.NonPublic | BindingFlags.Instance);

        var registrar = fields.FirstOrDefault(f => f.FieldType == typeof(ScheduledTaskRegistrar));
        Assert.IsNotNull(registrar, "CreateDefault 必须把真注册器接上（票尾第 7 条）");
        Assert.IsNotNull(registrar!.GetValue(service), "生产装配的注册器不得为 null");

        var definition = fields.FirstOrDefault(f => f.FieldType == typeof(ScheduledTaskDefinition));
        Assert.IsNotNull(definition, "CreateDefault 必须把真定义接上");
        Assert.IsNotNull(definition!.GetValue(service), "生产装配的任务定义不得为 null");

        var log = fields.FirstOrDefault(f => f.FieldType == typeof(IUpdateCheckLog));
        Assert.IsNotNull(log, "CreateDefault 必须把生产日志接上（AC3 的落点）");
        Assert.IsNotNull(log!.GetValue(service), "生产装配的日志不得为 null");
    }

    [TestMethod]
    public void AC6_half_wired_registration_is_a_construction_error()
    {
        using var temp = new TempRoot("t15-half-wired");
        var store = NewStore(temp);
        var fake = new FakeSchtasks();
        var registrar = Registrar(fake, temp);

        // 只接一半是装配 bug：宁可构造期就炸，也不许静默退化成"不注册"。
        Assert.ThrowsException<ArgumentException>(
            () => new EnrollmentService(store, FixedProbe(), taskRegistrar: registrar));
        Assert.ThrowsException<ArgumentException>(
            () => new EnrollmentService(store, FixedProbe(), taskDefinition: Definition(temp)));
    }
}
