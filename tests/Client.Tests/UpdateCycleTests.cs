using System.Net;
using System.Text.Json;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Update;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T12：客户端更新循环接线。
///
/// 这一课的核心可判定点只有两条，所以用例都围着它们转：
/// ① **未注册时零网络**（连 ApiClient 都不许构造 —— 用会话工厂的调用次数证明）；
/// ② **判定只有一份**（冻结/已最新/降级都仍由 <see cref="ProgramInstallService"/> 产出，
///    本票只映射状态；最后一条端到端用例走真 <see cref="ApiClient"/> + 真安装编排把这一点锁死）。
///
/// 全部打本机回环（<see cref="LoopbackHttpServer"/>），不打外网、不碰真 N1MM、不弹窗。
/// </summary>
[TestClass]
public sealed class UpdateCycleTests
{
    // ---------- 本地上具（只在本文件用，不动既有断言/既有测试文件） ----------

    /// <summary>指向临时目录的设置存储；真实 DPAPI（与既有测试一致，不为测试伪造加密）。</summary>
    private static ClientSettingsStore StoreAt(TempRoot temp)
        => new(new DpapiTokenProtector(), Path.Combine(temp.Root, "ClubN1MM"));

    /// <summary>已注册：有地址、有令牌。</summary>
    private static ClientSettingsStore EnrolledStore(TempRoot temp, string serverUrl, string token = "token-t12")
    {
        var store = StoreAt(temp);
        store.Save(new ClientSettings { ServerUrl = serverUrl }, token);
        return store;
    }

    /// <summary>settings.json 存在但**没有令牌**（写入时直接给空密文）。</summary>
    private static ClientSettingsStore StoreWithoutToken(TempRoot temp, string serverUrl)
    {
        var store = StoreAt(temp);
        Directory.CreateDirectory(store.DirectoryPath);
        File.WriteAllText(
            store.SettingsFilePath,
            JsonSerializer.Serialize(new ClientSettings { ServerUrl = serverUrl }, ClubJson.Options));
        return store;
    }

    /// <summary>构造一个安装链结局（只填用例关心的字段）。</summary>
    private static ProgramInstallOutcome InstallOutcome(
        ProgramInstallStatus status,
        ProgramInstallReason reason,
        string message = "测试结局")
        => new(status, reason, message, null, null, null, null, null, null, TimeSpan.Zero);

    /// <summary>记录调用参数的会话工厂 —— 它就是"ApiClient 有没有被构造"的机械判据。</summary>
    private sealed class RecordingSessionFactory
    {
        private readonly Func<CancellationToken, Task<ProgramInstallOutcome>> _install;

        public RecordingSessionFactory(Func<CancellationToken, Task<ProgramInstallOutcome>>? install = null)
            => _install = install ?? (_ => Task.FromResult(
                InstallOutcome(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        public int Calls { get; private set; }

        public Uri? LastAddress { get; private set; }

        public string? LastToken { get; private set; }

        public UpdateSession Create(Uri baseAddress, string deviceToken)
        {
            Calls++;
            LastAddress = baseAddress;
            LastToken = deviceToken;
            return new UpdateSession(_install);
        }
    }

    // ---------- AC4：退出码三档 ----------

    [TestMethod]
    public void AC4_exit_codes_map_to_the_three_agreed_buckets()
    {
        // 0 = 成功或无需动作（含已最新/冻结中/无推荐版/降级需确认，全都归在 Skipped 里）
        Assert.AreEqual(0, UpdateCheckRunner.ExitCodeFor(UpdateCycleStatus.Succeeded));
        Assert.AreEqual(0, UpdateCheckRunner.ExitCodeFor(UpdateCycleStatus.Skipped));
        Assert.AreEqual(0, UpdateCheckRunner.ExitCodeFor(UpdateCycleStatus.Busy), "Busy 也是『这次不用管』");

        // 1 = 失败（含"这次检查没做成"——见 AC4 之外的取舍，写在证据里）
        Assert.AreEqual(1, UpdateCheckRunner.ExitCodeFor(UpdateCycleStatus.Failed));
        Assert.AreEqual(1, UpdateCheckRunner.ExitCodeFor(UpdateCycleStatus.CheckFailed));

        // 2 = 未注册（没配置：不是失败，也不是崩溃）
        Assert.AreEqual(2, UpdateCheckRunner.ExitCodeFor(UpdateCycleStatus.NotEnrolled));
    }

    [TestMethod]
    public void AC4_an_undefined_status_has_no_exit_code_instead_of_a_silent_default()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(
            () => UpdateCheckRunner.ExitCodeFor((UpdateCycleStatus)999));
    }

    // ---------- AC2：未注册 → 不构造 ApiClient、不发 HTTP ----------

    [TestMethod]
    public async Task AC2_missing_settings_file_is_not_enrolled_and_never_builds_a_session()
    {
        using var temp = new TempRoot("update-no-settings");
        var store = StoreAt(temp); // 什么都没写
        var factory = new RecordingSessionFactory();
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, outcome.Describe());
        Assert.IsNull(outcome.Install, "没跑安装链就不许伪造一个安装结局");
        // C14 AC5：未注册路径也要留下"配置/数据那一步"的结局（新增字段非 null —— 本票只允许这一种补充）
        Assert.IsNotNull(outcome.Config);
        Assert.IsNotNull(outcome.Data);
        Assert.AreEqual(0, factory.Calls, "未注册时不得构造会话（因此 ApiClient 根本不存在）");
        StringAssert.Contains(outcome.Message, "settings.json", "原因要可读且指得出缺什么");
        Assert.IsFalse(UpdateCycleOutcome.NotEnrolled("x").IsSuccess, "未注册不算成功");
    }

    [TestMethod]
    public async Task AC2_missing_token_is_not_enrolled_and_sends_no_http_at_all()
    {
        // 关键：settings.json 里的地址**真的指向回环服务器** —— 若代码带着空令牌照样往下走，
        // 这份 requests 记录就会非空。于是"零网络"是被观测到的，而不是靠"没配地址"侥幸成立。
        using var temp = new TempRoot("update-no-token");
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok("{}"));
        var store = StoreWithoutToken(temp, server.BaseAddress.ToString());
        var factory = new RecordingSessionFactory();
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, outcome.Describe());
        Assert.AreEqual(0, factory.Calls, "缺令牌不得构造会话");
        Assert.AreEqual(0, server.Requests.Count, "缺令牌不得发任何 HTTP 请求（AC2）");
        StringAssert.Contains(outcome.Message, "令牌");
    }

    [TestMethod]
    public async Task AC2_blank_server_url_is_not_enrolled()
    {
        using var temp = new TempRoot("update-no-url");
        var store = EnrolledStore(temp, serverUrl: string.Empty);
        var factory = new RecordingSessionFactory();
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, outcome.Describe());
        Assert.AreEqual(0, factory.Calls);
        StringAssert.Contains(outcome.Message, "服务器地址");
    }

    [TestMethod]
    public async Task AC2_unusable_server_url_is_not_enrolled_rather_than_a_failure()
    {
        // 坏配置的下一步动作是"重跑首次运行把它改对"，与"未注册"同一种运维动作；
        // 归 1（失败）会让人去查服务端。取舍写在 .scratch/evidence/T12.md §取舍。
        using var temp = new TempRoot("update-bad-url");
        var store = EnrolledStore(temp, serverUrl: "这不是地址");
        var factory = new RecordingSessionFactory();
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, outcome.Describe());
        Assert.AreEqual(0, factory.Calls);
    }

    // ---------- T14 C7：区分「配置损坏」与「未注册」 ----------

    [TestMethod]
    public async Task C7_a_corrupt_settings_file_is_reported_as_damage_not_as_not_enrolled()
    {
        // 文件**在**，但不是 JSON：旧实现 Load() 返回 null → 报"没有 settings.json"，
        // 让人去查"是不是没装过"，方向完全错。损坏与不存在必须给出不同的可读原因。
        using var temp = new TempRoot("update-corrupt-json");
        var store = StoreAt(temp);
        Directory.CreateDirectory(store.DirectoryPath);
        File.WriteAllText(
            store.SettingsFilePath,
            "{ \"server_url\": [这不是 json",
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var factory = new RecordingSessionFactory();
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, "退出码语义不变（NotEnrolled → 2）");
        Assert.AreEqual(2, UpdateCheckRunner.ExitCodeFor(outcome.Status), "不新增退出码：仍是 2");
        Assert.AreEqual(0, factory.Calls, "配置损坏时也不许构造会话");
        StringAssert.Contains(outcome.Message, "配置损坏", "文件在但解析不了 = 配置损坏，措辞必须与『未注册』不同");
        StringAssert.Contains(outcome.Message, "settings.json", "仍要指得出是哪个文件");
    }

    [TestMethod]
    public async Task C7_an_undecryptable_token_is_reported_as_damage_not_as_missing_token()
    {
        // 合法 JSON、但令牌密文不是 DPAPI 能解的东西（换机/被截断）：旧实现与"根本没有令牌"同一条文案，
        // 运维分不清"还没登记"和"登记过但本机换了"。
        using var temp = new TempRoot("update-corrupt-token");
        var store = StoreAt(temp);
        Directory.CreateDirectory(store.DirectoryPath);
        var settings = new ClientSettings
        {
            ServerUrl = "http://127.0.0.1:65530/club",
            TokenProtectedBase64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("not-a-dpapi-blob")),
        };
        File.WriteAllText(
            store.SettingsFilePath,
            JsonSerializer.Serialize(settings, ClubJson.Options),
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var factory = new RecordingSessionFactory();
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, "退出码语义不变（NotEnrolled → 2）");
        Assert.AreEqual(2, UpdateCheckRunner.ExitCodeFor(outcome.Status), "不新增退出码：仍是 2");
        Assert.AreEqual(0, factory.Calls, "令牌解不开时不许构造会话（也就不会匿名发请求被 401）");
        StringAssert.Contains(outcome.Message, "配置损坏", "解不开的密文 = 配置损坏，不能报成『没有令牌』");
    }

    [TestMethod]
    public async Task C7_a_missing_file_still_says_not_enrolled_rather_than_damaged()
    {
        // 反向保险：两种原因真的**不同**，而不是全被塞进同一个文案
        using var temp = new TempRoot("update-missing-vs-corrupt");
        var store = StoreAt(temp); // 什么都没写：文件不存在
        var factory = new RecordingSessionFactory();
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, outcome.Describe());
        Assert.AreEqual(2, UpdateCheckRunner.ExitCodeFor(outcome.Status));
        StringAssert.Contains(outcome.Message, "未注册", "文件不存在仍是『未注册』");
        Assert.IsFalse(
            outcome.Message.Contains("配置损坏", StringComparison.Ordinal),
            "文件不存在不是损坏：不许两条分支给同一句话");
    }

    // ---------- T14 C8：HttpClient 复用（不再每周期新建） ----------

    [TestMethod]
    public async Task C8_two_cycles_on_one_instance_reuse_a_single_http_client()
    {
        using var temp = new TempRoot("update-http-reuse");

        // /api/state 一律 500 → 两个周期都以"检查没做成"结束，但 HTTP 真的发了两次。
        // 于是"复用"不可能是靠少跑一次造成的。
        using var server = new LoopbackHttpServer(_ => CannedResponse.Status(500, "{\"error\":\"模拟服务端不可用\"}"));
        var store = EnrolledStore(temp, server.BaseAddress.ToString(), "token-http");

        var created = 0;
        using var cycle = new UpdateCycle(
            store,
            sessionFactory: null, // 走**真**生产装配：这是唯一能证明生产路径复用 HttpClient 的办法
            httpClientFactory: () =>
            {
                created++;
                return new HttpClient { Timeout = ApiClient.DefaultTimeout };
            });

        var first = await cycle.RunOnceAsync();
        var second = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.CheckFailed, first.Status, first.Describe());
        Assert.AreEqual(UpdateCycleStatus.CheckFailed, second.Status, second.Describe());
        Assert.AreEqual(2, server.Requests.Count, "两个周期都必须真的发过 HTTP（复用不是『第二次没跑』）");
        Assert.AreEqual(1, created, "同一个 UpdateCycle 实例只该构造一次 HttpClient（旧实现是每周期两条：ApiClient + 下载器）");
    }

    [TestMethod]
    public async Task C8_disposing_the_cycle_releases_the_http_client_it_created()
    {
        using var temp = new TempRoot("update-http-dispose");
        using var server = new LoopbackHttpServer(_ => CannedResponse.Status(500, "{}"));
        var store = EnrolledStore(temp, server.BaseAddress.ToString(), "token-dispose");

        var handler = new DisposeTrackingHandler();
        var cycle = new UpdateCycle(
            store,
            sessionFactory: null,
            httpClientFactory: () => new HttpClient(handler));

        await cycle.RunOnceAsync();
        Assert.IsFalse(handler.Disposed, "跑完一个周期还不该释放：下一个周期要复用它");

        cycle.Dispose();
        Assert.IsTrue(handler.Disposed, "可被释放：常驻驱动 Dispose 时不得留下连接池");
    }

    [TestMethod]
    public void C8_reuses_the_client_across_notices_and_creates_it_lazily()
    {
        // 反向保险：没走到装配就不该建 HttpClient（未注册路径的"零 HTTP"性质不能被这个改动破坏）
        using var temp = new TempRoot("update-http-lazy");
        var store = StoreAt(temp); // 没有 settings.json
        var created = 0;
        using var cycle = new UpdateCycle(
            store,
            sessionFactory: null,
            httpClientFactory: () =>
            {
                created++;
                return new HttpClient();
            });

        var outcome = cycle.RunOnceAsync().GetAwaiter().GetResult();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, outcome.Describe());
        Assert.AreEqual(0, created, "没到装配会话那一步，就不该构造 HttpClient");
    }

    /// <summary>只用来观测"HttpClient 到底被释放了没"的 handler。</summary>
    private sealed class DisposeTrackingHandler : HttpMessageHandler
    {
        public bool Disposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    // ---------- AC1：已注册 → 用设置里的地址与令牌装配，然后交给既有安装编排 ----------

    [TestMethod]
    public async Task AC1_enrolled_cycle_feeds_the_settings_address_and_token_into_the_session()
    {
        using var temp = new TempRoot("update-wiring");
        var store = EnrolledStore(temp, "http://127.0.0.1:65531/club", "token-abc");
        var factory = new RecordingSessionFactory(_ => Task.FromResult(
            InstallOutcome(ProgramInstallStatus.Succeeded, ProgramInstallReason.InstalledVersionConfirmed, "装好了")));
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(1, factory.Calls, "已注册时恰好装配一次");
        Assert.AreEqual(new Uri("http://127.0.0.1:65531/club"), factory.LastAddress, "地址来自 settings.json（含路径前缀）");
        Assert.AreEqual("token-abc", factory.LastToken, "令牌解出来后原样挂上（D11）");
        Assert.AreEqual(UpdateCycleStatus.Succeeded, outcome.Status, outcome.Describe());
        Assert.IsNotNull(outcome.Install, "透传安装链的完整结局，供上层诊断");
        // C14 AC5：已注册路径同样要有两步的结局（本用例的会话没有装配它们 → NotWired，而不是 null）
        Assert.IsNotNull(outcome.Config);
        Assert.IsNotNull(outcome.Data);
        Assert.AreEqual("装好了", outcome.Message, "文案原样透传，不在本层重写");
    }

    [TestMethod]
    public async Task AC1_all_four_install_statuses_map_one_to_one_and_never_rejudge_the_reason()
    {
        // 这条是"不复制判定"的机械证据：三种 Skipped 原因（已最新/冻结/降级需确认/无推荐版）
        // 在映射里走的是**同一个分支**；用例只断言 Status/Reason 透传，不涉及任何版本比较。
        var cases = new (ProgramInstallStatus Status, ProgramInstallReason Reason, UpdateCycleStatus Expected, int Exit)[]
        {
            (ProgramInstallStatus.Succeeded, ProgramInstallReason.InstalledVersionConfirmed, UpdateCycleStatus.Succeeded, 0),
            (ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended, UpdateCycleStatus.Skipped, 0),
            (ProgramInstallStatus.Skipped, ProgramInstallReason.Frozen, UpdateCycleStatus.Skipped, 0),
            (ProgramInstallStatus.Skipped, ProgramInstallReason.NewerVersionRequiresConfirmation, UpdateCycleStatus.Skipped, 0),
            (ProgramInstallStatus.Skipped, ProgramInstallReason.NoRecommendedProgram, UpdateCycleStatus.Skipped, 0),
            (ProgramInstallStatus.Busy, ProgramInstallReason.AlreadyInProgress, UpdateCycleStatus.Busy, 0),
            (ProgramInstallStatus.Failed, ProgramInstallReason.HashMismatch, UpdateCycleStatus.Failed, 1),
            (ProgramInstallStatus.Failed, ProgramInstallReason.N1mmRunning, UpdateCycleStatus.Failed, 1),
        };

        using var temp = new TempRoot("update-mapping");

        foreach (var testCase in cases)
        {
            var store = EnrolledStore(temp, "http://127.0.0.1:65532");
            var factory = new RecordingSessionFactory(_ => Task.FromResult(
                InstallOutcome(testCase.Status, testCase.Reason, $"来自安装链：{testCase.Reason}")));
            var cycle = new UpdateCycle(store, factory.Create);

            var outcome = await cycle.RunOnceAsync();

            Assert.AreEqual(testCase.Expected, outcome.Status, $"{testCase.Status}/{testCase.Reason}");
            Assert.AreEqual(testCase.Exit, UpdateCheckRunner.ExitCodeFor(outcome.Status), $"{testCase.Status}/{testCase.Reason}");
            Assert.IsNotNull(outcome.Install, $"{testCase.Reason}：结局要透传");
            Assert.AreEqual(testCase.Reason, outcome.Install!.Reason, "原因不许在本层被改写");
            Assert.AreEqual($"来自安装链：{testCase.Reason}", outcome.Message);
        }
    }

    // ---------- 网络/协议失败：本次检查没做成 ----------

    [TestMethod]
    public async Task Network_failure_is_reported_as_an_incomplete_check_not_a_success()
    {
        // ProgramInstallService 刻意不吞 ApiException（"这次检查没做成"由调用方定策略），
        // 本票就是那个调用方：既不许把网络失败报成 0，也不许伪造一个安装失败结局。
        using var temp = new TempRoot("update-network-fail");
        var store = EnrolledStore(temp, "http://127.0.0.1:65533");
        var factory = new RecordingSessionFactory(_ => throw new ApiException(
            HttpStatusCode.ServiceUnavailable,
            string.Empty,
            "模拟：服务端不可达"));
        var cycle = new UpdateCycle(store, factory.Create);

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.CheckFailed, outcome.Status, outcome.Describe());
        Assert.AreEqual(1, UpdateCheckRunner.ExitCodeFor(outcome.Status), "检查没做成不能报 0");
        Assert.IsNull(outcome.Install, "没拿到安装结局就不许伪造");
        // C14 AC5：检查没做成时，两步的结局同样不许是 null（要说清"为什么没跑"）
        Assert.IsNotNull(outcome.Config);
        Assert.IsNotNull(outcome.Data);
        StringAssert.Contains(outcome.Message, "服务端不可达");
    }

    [TestMethod]
    public async Task A_bug_in_the_install_path_is_not_swallowed_into_a_quiet_success()
    {
        // 只有 ApiException 是"检查没做成"；其它异常是 bug，必须炸出来（宁可响，不许假绿）。
        using var temp = new TempRoot("update-bug");
        var store = EnrolledStore(temp, "http://127.0.0.1:65534");
        var factory = new RecordingSessionFactory(_ => throw new InvalidOperationException("模拟：代码 bug"));
        var cycle = new UpdateCycle(store, factory.Create);

        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => cycle.RunOnceAsync());
    }

    // ---------- AC5：只有精确的 --check 才走命令行 ----------

    [TestMethod]
    public void AC5_only_the_exact_check_switch_requests_the_cli_branch()
    {
        Assert.IsTrue(UpdateCheckRunner.IsRequested(new[] { "--check" }));
        Assert.IsTrue(UpdateCheckRunner.IsRequested(new[] { "无关参数", "--check", "另一个" }), "位置无关");
        Assert.IsFalse(UpdateCheckRunner.IsRequested(Array.Empty<string>()));
        Assert.IsFalse(UpdateCheckRunner.IsRequested(null));
        Assert.IsFalse(UpdateCheckRunner.IsRequested(new[] { "--checkx" }), "前缀不算");
        Assert.IsFalse(UpdateCheckRunner.IsRequested(new[] { "check" }));
        Assert.IsFalse(UpdateCheckRunner.IsRequested(new[] { "--CHECK" }), "精确匹配，不放宽大小写");
    }

    // ---------- AC3：stdout + 退出码 ----------

    [TestMethod]
    public async Task AC3_cli_prints_the_not_enrolled_outcome_and_returns_2()
    {
        using var temp = new TempRoot("update-cli-not-enrolled");
        var cycle = new UpdateCycle(StoreAt(temp), (_, _) => throw new InvalidOperationException("不该装配会话"));
        using var writer = new StringWriter();

        var exit = await UpdateCheckRunner.RunAsync(cycle, writer);

        var text = writer.ToString();
        Assert.AreEqual(2, exit, text);
        StringAssert.Contains(text, "status: NotEnrolled");
        StringAssert.Contains(text, "reason: -", "没有安装结局时 reason 写占位符，行数固定");
        StringAssert.Contains(text, "message:");
    }

    [TestMethod]
    public async Task AC3_cli_prints_status_reason_and_message_and_returns_0_for_a_skip()
    {
        using var temp = new TempRoot("update-cli-frozen");
        var store = EnrolledStore(temp, "http://127.0.0.1:65535");
        var factory = new RecordingSessionFactory(_ => Task.FromResult(
            InstallOutcome(ProgramInstallStatus.Skipped, ProgramInstallReason.Frozen, "服务器处于冻结窗口：本次只提示不安装")));
        var cycle = new UpdateCycle(store, factory.Create);
        using var writer = new StringWriter();

        var exit = await UpdateCheckRunner.RunAsync(cycle, writer);

        var text = writer.ToString();
        Assert.AreEqual(0, exit, text);
        StringAssert.Contains(text, "status: Skipped");
        StringAssert.Contains(text, "reason: Frozen");
        StringAssert.Contains(text, "message: 服务器处于冻结窗口");
    }

    // ---------- 端到端：真 ApiClient + 真 ProgramInstallService ----------

    [TestMethod]
    public async Task AC1_end_to_end_frozen_state_is_still_decided_by_the_program_install_service()
    {
        // 这条把"判定只有一份"钉死：UpdateCycle 自己不做任何判断，
        // 冻结是 ProgramInstallService 从 /api/state 的 freeze 字段读出来后拦下的。
        using var temp = new TempRoot("update-e2e-frozen");
        var bytes = TestPackages.Bytes(2048, 'Z');
        var package = TestPackages.Package(bytes);

        var stateJson = JsonSerializer.Serialize(
            new CompositionState(
                package,
                null,
                [],
                new FreezeStatus(true, new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.Zero)),
                UploadsEnabled: true,
                ServerTimeUtc: new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.Zero)),
            ClubJson.Options);

        using var server = new LoopbackHttpServer(request => request.Target switch
        {
            "/api/state" => CannedResponse.Ok(stateJson),
            _ => CannedResponse.Status(404, "{\"error\":\"冻结期不该有人来下载\"}"),
        });

        var installer = new CmdFakeInstaller(temp.Root, exitCode: 0);
        var byteSource = new FakeByteSource(bytes);
        var versionReader = new DelegateVersionReader(() => new N1mmVersion(1, 0, 10715, 0));

        // 生产装配的替身：真的 ApiClient + 真的 ProgramInstallService，只把"下载/进程/安装器"换成测试件。
        var service = new ProgramInstallService(
            TestProbes.From(versionReader),
            new ProgramPackageCache(new InstallerCache(temp.Combine("cache")), byteSource),
            new FakeProcessChecker(),
            installer);

        var store = EnrolledStore(temp, server.BaseAddress.ToString(), "token-e2e");
        var cycle = new UpdateCycle(store, (baseAddress, token) =>
        {
            var api = new ApiClient(baseAddress, token);
            return new UpdateSession(ct => service.EnsureRecommendedInstalledAsync(api, ct), api.Dispose);
        });

        using var writer = new StringWriter();
        var exit = await UpdateCheckRunner.RunAsync(cycle, writer);

        var text = writer.ToString();
        Assert.AreEqual(0, exit, text);
        StringAssert.Contains(text, "status: Skipped", text);
        StringAssert.Contains(text, "reason: Frozen", text);

        // 只拉了一次 /api/state，且令牌真的挂上了（D11）
        Assert.AreEqual(1, server.Requests.Count, "只该拉一次 /api/state");
        Assert.AreEqual("/api/state", server.Requests[0].Target);
        Assert.AreEqual("Bearer token-e2e", server.Requests[0].Header("Authorization"));

        // 冻结的两个"不"：不下载、不调安装器（这两条完全由 ProgramInstallService 决定）
        Assert.AreEqual(0, byteSource.Calls, "冻结期连包都不该下");
        Assert.AreEqual(0, installer.CallCount, "冻结期不许调安装器");
        Assert.IsFalse(installer.Ran);
    }
}
