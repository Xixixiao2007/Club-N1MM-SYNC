using System.Text;
using System.Text.Json;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Config;
using ClubN1MM.Client.Data;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Update;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// C14 —— 更新周期接线（票：<c>tickets/C14-client-wiring.md</c>）。
///
/// <para>本票的病根是"C11/C12 交付了可被调用的完整能力，但生产端零调用方"。所以这里的用例
/// <b>只回答一件事</b>：一次真实的更新周期里，这两个服务到底有没有被调用、以什么顺序、
/// 结局是否被如实记录 —— 而不是重测它们内部的语义（那是 C11/C12 的 29 条用例的活儿）。</para>
///
/// <para>装配纪律与 C11/C12 一致：对端是<b>真</b> <see cref="LoopbackHttpServer"/>（真 TCP + 真 HTTP/1.1 +
/// 真 <see cref="ApiClient"/>），两个服务是<b>真</b>服务，只有进程检查 / UserDir 定位 / 文件系统 / 时钟是注入件。
/// 于是"冻结期配置与数据照常执行"（D21）是<b>观测到的</b>（本机 ini 与 SupportFiles 真的被写了），
/// 而不是从一句委托的返回值推出来的。</para>
///
/// <para>⚠ 铁律：不读真注册表、不碰真实 N1MM ini、不启停 N1MM 进程、不打外网、不建真窗体。</para>
/// </summary>
[TestClass]
public sealed class UpdateCycleWiringTests
{
    /// <summary>注入时钟：备份名固定，断言与时区/秒边界无关。</summary>
    private static readonly DateTime FixedNow = new(2026, 12, 1, 12, 0, 0);

    /// <summary>配置包 id（整份用例固定 —— 每个用例各用自己的临时目录，不会互相污染）。</summary>
    private static readonly Guid ConfigPackageId = new("11111111-1111-1111-1111-111111111111");

    /// <summary>数据包 id。</summary>
    private static readonly Guid DataPackageId = new("22222222-2222-2222-2222-222222222222");

    /// <summary>数据包两个成员的假字节（构造出来的，不粘贴真实数据文件内容）。</summary>
    private const string NewMasterScp = "NEW-MASTER-SCP\r\n";

    private const string NewCty = "NEW-CTY\r\n";

    // ---------------------------------------------------------------- AC1

    [TestMethod]
    public async Task AC1_the_cycle_runs_install_then_config_then_data_in_that_order()
    {
        // AC1 的"固定顺序"是机械可判定的：三个委托各自记账，看调用次序。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        var calls = new List<string>();
        using var cycle = new UpdateCycle(harness.Store, (_, _) => new UpdateSession(
            _ =>
            {
                calls.Add("install");
                return Task.FromResult(Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended));
            },
            applyConfig: (_, _) =>
            {
                calls.Add("config");
                return Task.FromResult(ConfigStepOutcome.NotRun(UpdateStepSkipReason.Skipped, "测试：不关心结局"));
            },
            applyData: _ =>
            {
                calls.Add("data");
                return Task.FromResult(DataStepOutcome.NotRun(UpdateStepSkipReason.Skipped, "测试：不关心结局"));
            }));

        await cycle.RunOnceAsync();

        CollectionAssert.AreEqual(
            new[] { "install", "config", "data" },
            calls,
            "顺序：程序版本检查 → 配置落地 → 数据落地（AC1）");
    }

    [TestMethod]
    public async Task AC1_and_AC6_normal_path_applies_both_config_and_data()
    {
        // 正常路径必须落在**磁盘上**才算数：本机 ini 合成生效 + SupportFiles 两个文件被替换。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual("Applied", outcome.Config!.Status, outcome.Config.Describe());
        Assert.AreEqual(ConfigApplyStatus.Applied, outcome.Config.Apply!.Status, "服务的结局要原样带回");
        Assert.AreEqual("Applied", outcome.Data!.Status, outcome.Data.Describe());
        Assert.AreEqual(DataPackageApplyStatus.Applied, outcome.Data.Apply!.Status);

        // 共享层生效 + 个人项不丢（D6/D7 的那句话，在周期层面再证一次）
        var ini = File.ReadAllText(harness.Layout.LocalIniPath);
        StringAssert.Contains(ini, "Contest Type=CN-CLUB", ini);
        StringAssert.Contains(ini, "Operator=" + ConfigIniText.PersonalOperator, "个人项必须保留");

        // 数据真的落到 SupportFiles（落点名以磁盘既有拼写为准，C12）
        Assert.AreEqual(NewMasterScp, File.ReadAllText(harness.DataLayout.MasterScpPath));
        Assert.AreEqual(NewCty, File.ReadAllText(harness.DataLayout.CtyPath));
    }

    [TestMethod]
    public async Task AC1_a_failed_program_install_does_not_block_config_or_data()
    {
        // AC1 的"任一步失败不阻断后续步骤"：安装链报失败（不是抛异常）之后，两步照跑。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Failed, ProgramInstallReason.HashMismatch, "程序包校验失败")));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.Failed, outcome.Status, outcome.Describe());
        Assert.AreEqual("Applied", outcome.Config!.Status, "程序装失败不该拦配置：" + outcome.Config.Describe());
        Assert.AreEqual("Applied", outcome.Data!.Status, "程序装失败不该拦数据：" + outcome.Data.Describe());
        StringAssert.Contains(File.ReadAllText(harness.Layout.LocalIniPath), "Contest Type=CN-CLUB");
    }

    [TestMethod]
    public async Task AC1_a_failed_config_does_not_block_the_data_step()
    {
        // 配置被拒绝（N1MM 正在运行 → C11 的 fail-closed），数据仍要落地：两者互不依赖。
        using var harness = new Harness();
        harness.ProcessChecker.Running = "N1MM.exe";
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual("RefusedN1mmRunning", outcome.Config!.Status, outcome.Config.Describe());
        Assert.AreEqual("Applied", outcome.Data!.Status, "配置被拒不该拦数据：" + outcome.Data.Describe());
        Assert.AreEqual(NewCty, File.ReadAllText(harness.DataLayout.CtyPath));
    }

    [TestMethod]
    public async Task AC1_the_state_is_read_once_for_both_steps()
    {
        // 两步读的是同一份 /api/state。构造：配置被"已下架"挡在下载之前（所以没有 C11 那次内部状态读取），
        // 数据照常落地 —— 于是一次 /api/state 就是"两步共用"的机械证据（旧写法会是 2 次）。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, Guid.NewGuid()); // 选的不是服务器给的那一个 → NotOffered

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual("NotOffered", outcome.Config!.Status, outcome.Config.Describe());
        Assert.AreEqual("Applied", outcome.Data!.Status, outcome.Data.Describe());
        Assert.AreEqual(
            1,
            server.Requests.Count(request => request.Target == "/api/state"),
            "配置步与数据步必须共用同一次 /api/state（实得请求：" +
            string.Join(", ", server.Requests.Select(request => request.Target)) + "）");
    }

    /// <summary>
    /// C21 AC1 —— **配置缓存未命中**时，一个周期（配置真的下载 + 数据真的落地）只读 **1 次** `/api/state`。
    ///
    /// <para>这条是 C14 <see cref="AC1_the_state_is_read_once_for_both_steps"/> 的**加强版**：那条靠"配置已下架"
    /// 绕开了 C11 下载层内部的那次状态读取，于是"配置缓存未命中"这条真实路径没被覆盖。
    /// C21 之后下载层不再自己读状态，所以这里可以让配置**真的下载**（`FromCache == false`）而计数仍是 1。</para>
    ///
    /// <para>口径：与 C14 的同类用例一致 —— 「一个周期」= 配置 + 数据两步（安装步由用例给定）。
    /// 含真安装步的整周期另有它自己那一次读取（不在本票触摸集内，见 C21 证据 §明确没做的事）。</para>
    /// </summary>
    [TestMethod]
    public async Task AC1_a_cycle_with_a_config_cache_miss_reads_state_once()
    {
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        var outcome = await cycle.RunOnceAsync();

        // 前提先钉住：这条用例**确实**走了下载路径（否则它测的是另一条路）
        Assert.AreEqual("Applied", outcome.Config!.Status, outcome.Config.Describe());
        Assert.IsNotNull(outcome.Config.Apply, "配置步真的跑了");
        Assert.IsFalse(outcome.Config.Apply!.FromCache, "本用例必须是缓存**未命中**（真的下载一次配置包）");
        Assert.AreEqual("Applied", outcome.Data!.Status, outcome.Data.Describe());

        Assert.AreEqual(
            1,
            CountStateRequests(server),
            "配置下载 + 数据落地必须共用同一次 /api/state（下载层不许再自己读一次）。实得请求：" +
            string.Join(", ", server.Requests.Select(request => request.Target)));

        // 配置包确实只下一次（不是"少读一次状态、多下一次包"换来的）
        Assert.AreEqual(
            1,
            server.Requests.Count(request => request.Target.EndsWith("/download", StringComparison.Ordinal)),
            "配置包应恰好下载一次");
    }

    // ---------------------------------------------------------------- AC2 / D21

    [TestMethod]
    public async Task AC2_a_frozen_window_stops_only_the_install_and_still_applies_config_and_data()
    {
        // **D21 的钉子**：冻结窗口内不装版本（连程序包都不下、不调安装器），但配置与数据照常执行。
        // 走真 ProgramInstallService + 真 500 之外的完整路径：冻结判定仍只有它一份。
        using var harness = new Harness();
        var programBytes = TestPackages.Bytes(2048, 'Z');
        var frozen = new FreezeStatus(true, new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        using var server = ServerFor(new ServerModel
        {
            Program = TestPackages.Package(programBytes),
            Config = ConfigRef(),
            Data = DataRef(),
            Freeze = frozen,
        });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        var installer = new CmdFakeInstaller(harness.Root, exitCode: 0);
        var byteSource = new FakeByteSource(programBytes);
        var installService = new ProgramInstallService(
            TestProbes.From(new DelegateVersionReader(() => new N1mmVersion(1, 0, 10715, 0))),
            new ProgramPackageCache(new InstallerCache(harness.Combine("installer-cache")), byteSource),
            harness.ProcessChecker,
            installer);

        var api = new ApiClient(server.BaseAddress, "token-c14");
        var steps = harness.BuildSteps(api);
        using var cycle = new UpdateCycle(harness.Store, (_, _) => new UpdateSession(
            ct => installService.EnsureRecommendedInstalledAsync(api, ct),
            api.Dispose,
            steps.ApplyConfigAsync,
            steps.ApplyDataAsync));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.Skipped, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.Frozen, outcome.Install!.Reason, "冻结仍由安装链判定（本层没有第二份判定）");
        Assert.AreEqual(0, installer.CallCount, "冻结期不许调安装器");
        Assert.AreEqual(0, byteSource.Calls, "冻结期连程序包都不该下");

        // 这两条就是 D21：冻结不许蔓延到配置与数据
        Assert.AreEqual("Applied", outcome.Config!.Status, "冻结期配置必须照常执行：" + outcome.Config.Describe());
        Assert.AreEqual("Applied", outcome.Data!.Status, "冻结期数据必须照常执行：" + outcome.Data.Describe());
        StringAssert.Contains(File.ReadAllText(harness.Layout.LocalIniPath), "Contest Type=CN-CLUB");
        Assert.AreEqual(NewMasterScp, File.ReadAllText(harness.DataLayout.MasterScpPath));
    }

    // ---------------------------------------------------------------- AC3

    [TestMethod]
    public async Task AC3_no_selection_skips_config_with_zero_downloads()
    {
        // 设置里没有选择 → 不调用配置服务、**一个配置包都不下载**；结局稳定可机读。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, selectedConfig: null);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual("Skipped", outcome.Config!.Status);
        Assert.AreEqual("config: skipped(no-selection)", outcome.Config.Message);
        Assert.IsNull(outcome.Config.Apply, "没调用服务就不许伪造一个服务结局");
        Assert.AreEqual(
            0,
            server.Requests.Count(request => request.Target.EndsWith("/download", StringComparison.Ordinal)),
            "没选配置就不该下载任何配置包（AC6 的『零次下载』）");

        // 数据没有"选中"一说，照常落地
        Assert.AreEqual("Applied", outcome.Data!.Status, outcome.Data.Describe());
    }

    [TestMethod]
    public async Task AC3_a_delisted_config_is_reported_and_never_substituted()
    {
        // 设置里选中的包不在本次 configs[] 里 → "已下架"，**绝不改选服务器给的另一个配置**。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, Guid.NewGuid()); // 选中的 id 服务器没有

        var iniBefore = File.ReadAllText(harness.Layout.LocalIniPath);
        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual("NotOffered", outcome.Config!.Status, outcome.Config.Describe());
        Assert.IsNull(outcome.Config.Apply, "服务根本没被调用");
        Assert.AreEqual(
            0,
            server.Requests.Count(request => request.Target.EndsWith("/download", StringComparison.Ordinal)),
            "已下架时不许下载**任何**配置包（尤其不许把服务器给的那个装上去）");
        Assert.AreEqual(iniBefore, File.ReadAllText(harness.Layout.LocalIniPath), "本机 ini 一字未动");
        Assert.AreEqual("Applied", outcome.Data!.Status, "配置没成，数据照常");
    }

    [TestMethod]
    public async Task AC3_the_data_step_skips_when_the_server_has_no_data_package()
    {
        // 服务器本次没有数据包 = 无事可做（Skipped），不是失败。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = null });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual("Skipped", outcome.Data!.Status);
        StringAssert.Contains(outcome.Data.Message, "no-data-package");
        Assert.IsNull(outcome.Data.Apply);
        Assert.AreEqual("Applied", outcome.Config!.Status, "没有数据包不该拦配置：" + outcome.Config.Describe());
    }

    [TestMethod]
    public void AC3_the_selected_config_id_round_trips_through_settings_json()
    {
        // 新字段的落盘形状：snake_case + 可空。用真 store 往返（PS 5.1 探针不能给 .NET 8 的序列化背书）。
        using var harness = new Harness();
        harness.Enroll(new Uri("http://127.0.0.1:65001/club"), ConfigPackageId);

        var raw = File.ReadAllText(harness.Store.SettingsFilePath);
        StringAssert.Contains(raw, "selected_config_package_id", "落盘名必须是 ClubJson 的 snake_case");
        StringAssert.Contains(raw, ConfigPackageId.ToString("D"));

        var reloaded = harness.Store.Load();
        Assert.IsNotNull(reloaded);
        Assert.AreEqual(ConfigPackageId, reloaded!.SelectedConfigPackageId, "往返后是同一个 id");

        // 没选过 = null（老 settings.json 里没有这个键时也必须能读）
        using var fresh = new Harness();
        fresh.Enroll(new Uri("http://127.0.0.1:65002/club"));
        Assert.IsNull(fresh.Store.Load()!.SelectedConfigPackageId, "没选过必须是 null，而不是 Guid.Empty");
    }

    // ---------------------------------------------------------------- AC4

    [TestMethod]
    public async Task AC4_cli_prints_the_two_new_lines_and_keeps_the_program_exit_code()
    {
        // stdout 追加两行 config:/data:（ASCII + 枚举稳定名）；既有三行与退出码语义不动。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));
        using var writer = new StringWriter();

        var exit = await UpdateCheckRunner.RunAsync(cycle, writer);

        var text = writer.ToString();
        Assert.AreEqual(0, exit, text);
        StringAssert.Contains(text, "status: Skipped", text);
        StringAssert.Contains(text, "reason: AlreadyAtRecommended", text);
        StringAssert.Contains(text, "message:", text);
        StringAssert.Contains(text, "config: Applied", "配置步的稳定名要能机读（AC4）：" + text);
        StringAssert.Contains(text, "data: Applied", "数据步的稳定名要能机读（AC4）：" + text);
    }

    [TestMethod]
    public async Task AC4_config_and_data_failures_never_change_the_exit_code()
    {
        // 退出码仍由**程序版本**的结局唯一决定：程序侧成功（0），配置被拒 + 数据校验失败 → 仍 0。
        using var harness = new Harness();
        harness.ProcessChecker.Running = "N1MM.exe"; // 配置步：RefusedN1mmRunning
        using var server = ServerFor(new ServerModel
        {
            Config = ConfigRef(),
            Data = DataRef(),
            TamperMasterScp = true, // 数据步：FailedChecksum
        });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Succeeded, ProgramInstallReason.InstalledVersionConfirmed)));
        using var writer = new StringWriter();

        var exit = await UpdateCheckRunner.RunAsync(cycle, writer);

        var text = writer.ToString();
        Assert.AreEqual(0, exit, "配置/数据失败不许改退出码：" + text);
        StringAssert.Contains(text, "status: Succeeded", text);
        StringAssert.Contains(text, "config: RefusedN1mmRunning", text);
        StringAssert.Contains(text, "data: FailedChecksum", text);
    }

    [TestMethod]
    public async Task AC4_an_empty_data_package_is_reported_as_refused_empty_package()
    {
        // C17 / D23：`kind=data` 但清单零成员时，`--check` 的 data: 行必须是一个**固定 ASCII 标识**。
        // 不许是 `Applied` —— 那会让 UI / 日志显示"已是最新"，而磁盘上一个字节都没写。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = EmptyDataRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        var masterBefore = File.ReadAllText(harness.DataLayout.MasterScpPath);
        var ctyBefore = File.ReadAllText(harness.DataLayout.CtyPath);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));
        using var writer = new StringWriter();

        var exit = await UpdateCheckRunner.RunAsync(cycle, writer);

        var text = writer.ToString();
        Assert.AreEqual(0, exit, "空数据包不得改退出码（退出码只由程序版本结局决定）：" + text);

        var dataLines = text
            .Split('\n')
            .Where(line => line.StartsWith("data: ", StringComparison.Ordinal))
            .ToArray();
        Assert.AreEqual(1, dataLines.Length, "data: 行必须恰好一条：" + text);
        Assert.AreEqual(
            "data: refused-empty-package",
            dataLines[0].TrimEnd('\r'),
            "零成员的数据包要有自己的稳定标识，不得写成 Applied：" + text);

        // "没写盘"要证的是**数据这一步**没写盘：配置步照常生效（D21），所以 ini 会变，不能拿它当判据。
        Assert.AreEqual(masterBefore, File.ReadAllText(harness.DataLayout.MasterScpPath), "空数据包不该动任何落点文件");
        Assert.AreEqual(ctyBefore, File.ReadAllText(harness.DataLayout.CtyPath), "同上");

        // 词表纪律（"词汇表变更一次一条"）：只给**这一个**新结局换标识，既有六个仍是枚举名。
        // 这几条同时是"不许顺手改名其它结局"的机械钉子。
        Assert.AreEqual("Applied", StatusName(DataPackageApplyStatus.Applied));
        Assert.AreEqual("RefusedNotInstalled", StatusName(DataPackageApplyStatus.RefusedNotInstalled));
        Assert.AreEqual("RefusedUnknownFile", StatusName(DataPackageApplyStatus.RefusedUnknownFile));
        Assert.AreEqual("FailedDownload", StatusName(DataPackageApplyStatus.FailedDownload));
        Assert.AreEqual("FailedChecksum", StatusName(DataPackageApplyStatus.FailedChecksum));
        Assert.AreEqual("FailedWrite", StatusName(DataPackageApplyStatus.FailedWrite));

        // D24 要把 config= / data= 塞进同一行，所以值域里不许有空白
        var emptyName = StatusName(DataPackageApplyStatus.RefusedEmptyPackage);
        Assert.AreEqual("refused-empty-package", emptyName, "AC4 建议的固定标识");
        Assert.IsFalse(emptyName.Any(char.IsWhiteSpace), "稳定标识里不得出现空格（D24 的行格式要求）");
        Assert.IsFalse(StepFor(DataPackageApplyStatus.RefusedEmptyPackage).IsApplied, "步骤层同样不是『已应用』");
    }

    /// <summary>
    /// C21 AC4 —— **配置缓存命中**时同样不额外读 state（每周期仍是 1 次），且不重下配置包。
    ///
    /// <para>构造：同一个 <see cref="Harness"/>（同一个缓存目录）跑**两个**周期。`CycleFor` 的会话工厂
    /// 每周期给一条新 <see cref="ApiClient"/> + 新 <see cref="ConfigDataSteps"/>，所以 C14 的懒取缓存
    /// **不跨周期** —— 第二周期的一次读取必须是它自己那次，不能靠"上一周期的缓存还在"。这正是 AC4 要钉的。</para>
    /// </summary>
    [TestMethod]
    public async Task AC4_a_cycle_with_a_config_cache_hit_reads_state_once_and_downloads_nothing()
    {
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        // 第一周期把配置缓存喂热
        var first = await cycle.RunOnceAsync();
        Assert.AreEqual("Applied", first.Config!.Status, first.Config.Describe());
        Assert.IsFalse(first.Config.Apply!.FromCache, "第一周期必须是缓存未命中（否则本用例的前提不成立）");
        Assert.AreEqual(1, CountStateRequests(server), "第一周期（缓存未命中）也只能读一次");

        var requestsBeforeSecond = server.Requests.Count;

        // 第二周期：同一份磁盘缓存 → 命中，不发 /download
        var second = await cycle.RunOnceAsync();

        Assert.AreEqual("Applied", second.Config!.Status, second.Config.Describe());
        Assert.IsTrue(second.Config.Apply!.FromCache, "第二周期必须走缓存（AC4 的前提）");
        Assert.AreEqual(
            1,
            CountStateRequests(server, requestsBeforeSecond),
            "缓存命中时也不得额外读 state（AC4）。第二周期的请求：" +
            string.Join(", ", server.Requests.Skip(requestsBeforeSecond).Select(request => request.Target)));
        Assert.AreEqual(
            0,
            server.Requests.Skip(requestsBeforeSecond).Count(request => request.Target.EndsWith("/download", StringComparison.Ordinal)),
            "缓存命中不许再下配置包");
    }

    // ---------------------------------------------------------------- AC5

    [TestMethod]
    public async Task AC5_both_step_outcomes_are_non_null_on_every_cycle_path()
    {
        // AC5：两条路都要留下"这一步的结局"，包括"根本没法跑"的那两条。
        using var notEnrolled = new Harness();
        using var notEnrolledCycle = new UpdateCycle(
            notEnrolled.Store,
            (_, _) => throw new InvalidOperationException("未注册不该装配会话"));
        var a = await notEnrolledCycle.RunOnceAsync();
        Assert.IsNotNull(a.Config, "未注册也要说清配置那一步的结局");
        Assert.IsNotNull(a.Data, "未注册也要说清数据那一步的结局");
        Assert.AreEqual("NotEnrolled", a.Config!.Status);
        Assert.AreEqual("NotEnrolled", a.Data!.Status);

        using var broken = new Harness();
        using var brokenServer = ServerFor(new ServerModel());
        broken.Enroll(brokenServer.BaseAddress);
        using var brokenCycle = CycleFor(broken, brokenServer, _ => throw new ApiException(
            System.Net.HttpStatusCode.ServiceUnavailable, string.Empty, "模拟：服务端不可达"));
        var b = await brokenCycle.RunOnceAsync();
        Assert.IsNotNull(b.Config);
        Assert.IsNotNull(b.Data);
        Assert.AreEqual("CheckFailed", b.Config!.Status, b.Config.Describe());
        Assert.AreEqual("CheckFailed", b.Data!.Status, b.Data.Describe());

        using var ok = new Harness();
        using var okServer = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        ok.Enroll(okServer.BaseAddress, ConfigPackageId);
        using var okCycle = CycleFor(ok, okServer, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));
        var c = await okCycle.RunOnceAsync();
        Assert.IsNotNull(c.Config);
        Assert.IsNotNull(c.Data);
        Assert.AreEqual("Applied", c.Config!.Status, c.Config.Describe());
        Assert.AreEqual("Applied", c.Data!.Status, c.Data.Describe());
    }

    [TestMethod]
    public async Task AC5_a_config_failure_keeps_its_service_outcome()
    {
        // 失败时结局**不许被吞成 null**：服务跑了就把它整份带回来（含原因），供 --check / UI 呈现。
        using var harness = new Harness();
        harness.ProcessChecker.Running = "N1MM.exe";
        using var server = ServerFor(new ServerModel { Config = ConfigRef() });
        harness.Enroll(server.BaseAddress, ConfigPackageId);

        using var cycle = CycleFor(harness, server, _ => Task.FromResult(
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended)));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual("RefusedN1mmRunning", outcome.Config!.Status, outcome.Config.Describe());
        Assert.IsNotNull(outcome.Config.Apply, "服务真的跑了，就必须带回它的结局");
        Assert.AreEqual(ConfigApplyStatus.RefusedN1mmRunning, outcome.Config.Apply!.Status);
        StringAssert.Contains(outcome.Config.Apply.Message, "N1MM", "原因要能读");
    }

    [TestMethod]
    public void AC4_the_step_vocabularies_never_collide_with_the_service_vocabularies()
    {
        // --check 的 config:/data: 值是"服务结局名 **或** 步骤原因名"二选一的字符串（AC4 要机读、
        // AC3 要 Skipped）。两套词表一旦重叠，"config: Skipped"就分不清是"没选配置"还是"服务自己跳过了"
        // —— 这两件事对人的下一步动作完全不同。用一个用例把"不相交"钉成契约。
        var serviceNames = Enum.GetNames<ConfigApplyStatus>()
            .Concat(Enum.GetNames<DataPackageApplyStatus>())
            .ToHashSet(StringComparer.Ordinal);

        var stepNames = Enum.GetNames<UpdateStepSkipReason>();
        foreach (var name in stepNames)
        {
            Assert.IsFalse(
                serviceNames.Contains(name),
                $"步骤原因名 {name} 与服务结局枚举重名：--check 的 config:/data: 行就分不清来源了");
        }

        Assert.IsTrue(stepNames.Contains(nameof(UpdateStepSkipReason.Skipped)), "AC3 明文要求『未选择』的稳定名就是 Skipped");
        Assert.IsTrue(stepNames.Contains(nameof(UpdateStepSkipReason.NotOffered)), "AC3 的『已下架』需要自己的稳定名");
    }

    // ---------------------------------------------------------------- AC6

    [TestMethod]
    public async Task AC5_a_session_without_the_steps_reports_not_wired_instead_of_lying()
    {
        // 生产装配永远提供两步；手工装配的替身可能不给（既有 UpdateCycleTests 就是这么造的）。
        // 这种情况必须说"没装配"，不许谎报成"没有选配置"或"服务器没有数据包" ——
        // 否则读日志的人会去查一个根本不存在的原因。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel());
        harness.Enroll(server.BaseAddress, ConfigPackageId);
        using var cycle = new UpdateCycle(
            harness.Store,
            (_, _) => new UpdateSession(_ => Task.FromResult(
                Install(ProgramInstallStatus.Skipped, ProgramInstallReason.AlreadyAtRecommended))));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual("NotWired", outcome.Config!.Status, outcome.Config.Describe());
        Assert.AreEqual("NotWired", outcome.Data!.Status, outcome.Data.Describe());
        Assert.IsNull(outcome.Config.Apply, "没装配就没有服务结局");
        Assert.AreEqual(0, server.Requests.Count, "没装配就不该有谁去发请求");
    }

    [TestMethod]
    public async Task AC6_a_not_enrolled_cycle_records_both_steps_and_sends_no_http()
    {
        // 未注册 = 原地早退：不装配会话、不发任何请求，两步都记 NotEnrolled。
        using var harness = new Harness();
        using var server = ServerFor(new ServerModel { Config = ConfigRef(), Data = DataRef() });
        harness.EnrollWithoutToken(server.BaseAddress);
        using var cycle = new UpdateCycle(
            harness.Store,
            (_, _) => throw new InvalidOperationException("未注册不该装配会话"));

        var outcome = await cycle.RunOnceAsync();

        Assert.AreEqual(UpdateCycleStatus.NotEnrolled, outcome.Status, outcome.Describe());
        Assert.AreEqual("NotEnrolled", outcome.Config!.Status);
        Assert.AreEqual("NotEnrolled", outcome.Data!.Status);
        Assert.AreEqual(0, server.Requests.Count, "未注册时一个请求都不许发");
    }

    // ---------------------------------------------------------------- 夹具

    private static ConfigOption ConfigRef(Guid? packageId = null)
        => new(
            packageId ?? ConfigPackageId,
            "v3",
            "club-shared-v3.ini",
            Sha(ConfigIniText.Shared()));

    private static DataPackageRef DataRef()
        => new(
            DataPackageId,
            "v2020.03",
            "<unit-digest-not-used-by-the-service>",
            Size: 0,
            Files:
            [
                new PackageFileInfo("MASTER.SCP", Sha(NewMasterScp)),
                new PackageFileInfo("wl_cty.dat", Sha(NewCty)),
            ]);

    /// <summary>服务器下发的数据包**存在但零成员**（C17：服务端登记不一致的那种包）。</summary>
    private static DataPackageRef EmptyDataRef()
        => new(
            DataPackageId,
            "v2020.03-empty",
            "<unit-digest-not-used-by-the-service>",
            Size: 0,
            Files: []);

    /// <summary>把服务结局包成步骤结局（AC4 的稳定名就在这一步生成）。</summary>
    private static DataStepOutcome StepFor(DataPackageApplyStatus status)
        => DataStepOutcome.FromService(new DataPackageApplyOutcome(
            status, "测试：只关心稳定名", DataPackageId, "v2020.03", @"C:\N1MM", [], TimeSpan.Zero));

    private static string StatusName(DataPackageApplyStatus status) => StepFor(status).Status;

    private static string Sha(string text) => TestPackages.Sha256(Encoding.UTF8.GetBytes(text));

    /// <summary>本服务器收到过多少次 <c>/api/state</c>（C21 的计数判据）。</summary>
    private static int CountStateRequests(LoopbackHttpServer server, int from = 0)
        => server.Requests.Skip(from).Count(request => request.Target == "/api/state");

    private static ProgramInstallOutcome Install(
        ProgramInstallStatus status,
        ProgramInstallReason reason,
        string message = "测试结局")
        => new(status, reason, message, null, null, null, null, null, null, TimeSpan.Zero);

    /// <summary>
    /// 一条"一次周期"的装配：会话工厂每次给一条**新** <see cref="ApiClient"/>（由会话销毁时释放），
    /// 两步是真服务（<see cref="Harness.BuildSteps"/>），安装那一步由用例给定。
    /// </summary>
    private static UpdateCycle CycleFor(
        Harness harness,
        LoopbackHttpServer server,
        Func<CancellationToken, Task<ProgramInstallOutcome>> install)
        => new(harness.Store, (_, _) =>
        {
            var api = new ApiClient(server.BaseAddress, "token-c14");
            var steps = harness.BuildSteps(api);
            return new UpdateSession(install, api.Dispose, steps.ApplyConfigAsync, steps.ApplyDataAsync);
        });

    /// <summary>回环服务器扮演的那台服务器：状态里有什么、包体是什么。</summary>
    private sealed class ServerModel
    {
        /// <summary>本次 <c>configs[]</c> 唯一的一项（配置步的"在清单里 / 已下架"都靠它构造）。</summary>
        public ConfigOption? Config { get; init; }

        /// <summary>本次 <c>data</c>（null = 服务器没有数据包）。</summary>
        public DataPackageRef? Data { get; init; }

        public PackageRef? Program { get; init; }

        public FreezeStatus? Freeze { get; init; }

        /// <summary>让 MASTER.SCP 的字节与清单声明不符（制造校验失败）。</summary>
        public bool TamperMasterScp { get; init; }
    }

    /// <summary>
    /// 回环服务器：<c>/api/state</c>、配置包 <c>/download</c>、数据包 <c>/files</c> 与
    /// <c>/files/{sha256}</c>。形状由 <see cref="CompositionState"/> + <see cref="ClubJson"/> 序列化而来
    /// （不手写 JSON，避免 fixture 写歪）。
    /// </summary>
    private static LoopbackHttpServer ServerFor(ServerModel model) => new(request =>
    {
        var target = request.Target;

        if (model.Data is { } data)
        {
            var memberPrefix = $"/api/packages/{data.PackageId:D}/files/";
            if (target.StartsWith(memberPrefix, StringComparison.Ordinal))
            {
                var body = MemberBody(model, target[memberPrefix.Length..]);
                return body is null
                    ? CannedResponse.Status(404, "{\"error\":\"no such member\"}")
                    : CannedResponse.Ok(body);
            }

            if (target == $"/api/packages/{data.PackageId:D}/files")
            {
                return CannedResponse.Ok(JsonSerializer.Serialize(data.Files, ClubJson.Options));
            }
        }

        if (model.Config is { } config && target == $"/api/packages/{config.PackageId:D}/download")
        {
            return CannedResponse.Ok(ConfigIniText.Shared());
        }

        if (target == "/api/state")
        {
            var configs = model.Config is null ? Array.Empty<ConfigOption>() : [model.Config];
            return CannedResponse.Ok(JsonSerializer.Serialize(
                new CompositionState(
                    model.Program,
                    model.Data,
                    configs,
                    model.Freeze,
                    UploadsEnabled: true,
                    ServerTimeUtc: new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)),
                ClubJson.Options));
        }

        return CannedResponse.Status(404, "{\"error\":\"not found\"}");
    });

    /// <summary>成员字节：按清单里声明的 sha 反查（≥ 篡改时故意发别的字节）。</summary>
    private static string? MemberBody(ServerModel model, string sha256)
    {
        if (sha256 == Sha(NewMasterScp))
        {
            return model.TamperMasterScp ? "TAMPERED-MASTER-SCP\r\n" : NewMasterScp;
        }

        return sha256 == Sha(NewCty) ? NewCty : null;
    }

    /// <summary>
    /// 一套"已注册 + 本机有 N1MM（合成的假 ini）"的现场：临时设置目录、临时 N1MM 目录、
    /// 注入的进程检查与可共享的装配件。<see cref="Dispose"/> 清掉两处临时目录。
    /// </summary>
    private sealed class Harness : IDisposable
    {
        private readonly ConfigTempRoot _n1mm = new();
        private readonly TempRoot _temp = new("c14-wiring");

        public Harness()
        {
            Layout = new ConfigLayout(_n1mm);
            DataLayout = DataLayout.Create(_n1mm, withExistingFiles: true);
            Store = new ClientSettingsStore(new DpapiTokenProtector(), Path.Combine(_temp.Root, "ClubN1MM"));
        }

        public ConfigLayout Layout { get; }

        public DataLayout DataLayout { get; }

        public ClientSettingsStore Store { get; }

        public FakeProcessChecker ProcessChecker { get; } = new();

        /// <summary>临时根目录（假安装器脚本、安装链缓存都落在这里）。</summary>
        public string Root => _temp.Root;

        public string CacheRoot => _temp.Combine("cache");

        public string Combine(string name) => _temp.Combine(name);

        public string LocalIniPath => Layout.LocalIniPath;

        /// <summary>已注册：有地址、有令牌，可带一个选中的配置包 id。</summary>
        public void Enroll(Uri baseAddress, Guid? selectedConfig = null)
            => Store.Save(
                new ClientSettings
                {
                    ServerUrl = baseAddress.ToString(),
                    SelectedConfigPackageId = selectedConfig,
                },
                "token-c14");

        /// <summary>有地址但**没有令牌**：让"已注册路径"卡在解令牌那一步（证明零请求）。</summary>
        public void EnrollWithoutToken(Uri baseAddress)
        {
            Directory.CreateDirectory(Store.DirectoryPath);
            File.WriteAllText(
                Store.SettingsFilePath,
                JsonSerializer.Serialize(new ClientSettings { ServerUrl = baseAddress.ToString() }, ClubJson.Options));
        }

        /// <summary>真实两步服务：C11/C12 的服务原样装配，只换掉"本机环境"那几件。</summary>
        public ConfigDataSteps BuildSteps(ApiClient api)
        {
            var locator = ConfigLocators.For(Layout.UserDirectory);
            return new ConfigDataSteps(
                api,
                new ConfigApplyService(
                    api,
                    new ConfigSynthesisService(ProcessChecker, locator, PhysicalConfigFileSystem.Instance),
                    ProcessChecker,
                    locator,
                    CacheRoot),
                new DataPackageApplyService(api, locator, PhysicalDataFileSystem.Instance, () => FixedNow));
        }

        public void Dispose()
        {
            _n1mm.Dispose();
            _temp.Dispose();
        }
    }
}
