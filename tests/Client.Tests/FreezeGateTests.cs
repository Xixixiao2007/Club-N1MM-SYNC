using System.Reflection;
using System.Text;
using System.Text.Json;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T6 的客户端侧：AC4（冻结期内只提示不安装）+ AC5（本机更高时永不自动降级）。
///
/// 两条都走**真** <see cref="EnsureRecommendedInstalledAsync"/> 路径 —— 也就是从 <c>GET /api/state</c>
/// 进门的那个入口，而不是直接调 <see cref="ProgramInstallService.EnsureInstalledAsync"/>。
/// 这是 T6 插桩的位置：AC4 的门禁必须挡在**编排入口**，否则 UI 的"检查更新"一按就绕过它。
///
/// 对端仍是本机回环服务器（<see cref="LoopbackHttpServer"/>）：不打外网、不碰真 N1MM。
/// </summary>
[TestClass]
public sealed class FreezeGateTests
{
    private static readonly DateTimeOffset MondayNoon = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);

    private static string StateJson(CompositionState state) =>
        JsonSerializer.Serialize(state, ClubJson.Options);

    private static CompositionState StateWith(FreezeStatus? freeze, PackageRef? program, DateTimeOffset serverTime) =>
        new(program, null, [], freeze, UploadsEnabled: true, ServerTimeUtc: serverTime);

    // ---------- AC4：冻结期内只提示不安装 ----------

    [TestMethod]
    public async Task AC4_frozen_window_skips_without_downloading_or_installing()
    {
        using var temp = new TempRoot("freeze-gate");
        var bytes = TestPackages.Bytes(2048, 'F');
        var package = TestPackages.Package(bytes);

        // 冻结中，但**确实**有一个该装的推荐版：这才证明"不动手"是冻结拦下的，不是没东西可装
        var stateJson = StateJson(StateWith(
            new FreezeStatus(true, MondayNoon),
            package,
            serverTime: new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.Zero)));

        using var server = new LoopbackHttpServer(request => request.Target switch
        {
            "/api/state" => CannedResponse.Ok(stateJson),
            _ => CannedResponse.Status(404, "{\"error\":\"冻结期不该有人来下载\"}"),
        });

        var installer = new CmdFakeInstaller(temp.Root, exitCode: 0);
        var byteSource = new FakeByteSource(bytes);
        var versionReader = new DelegateVersionReader(() => new N1mmVersion(1, 0, 10715, 0));
        var cache = new InstallerCache(temp.Combine("cache"));
        var service = new ProgramInstallService(
            TestProbes.From(versionReader),
            new ProgramPackageCache(cache, byteSource),
            new FakeProcessChecker(),
            installer);

        using var api = new ApiClient(server.BaseAddress, "token-freeze");
        var outcome = await service.EnsureRecommendedInstalledAsync(api);

        Assert.AreEqual(ProgramInstallStatus.Skipped, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.Frozen, outcome.Reason);
        Assert.IsTrue(outcome.IsSuccess, "冻结不是失败：对调用方而言是『现在不用管』");

        // AC4 的两个"不"：不下载、不进安装步骤
        Assert.AreEqual(0, byteSource.Calls, "冻结期连包都不该下（AC4）");
        Assert.AreEqual(0, installer.CallCount, "冻结期不许调安装器（AC4）");
        Assert.IsFalse(installer.Ran, "假安装器的标记文件必须不存在：它是『安装器真的跑过』的硬证据");

        // 连安装链都没进：版本探测都没发生
        Assert.AreEqual(0, versionReader.Reads, "冻结期不该进安装链（连本机版本都不用读）");

        // 只拉了一次 /api/state，没有别的请求（尤其是没有 /download）
        Assert.AreEqual(1, server.Requests.Count, "冻结期只该拉一次 /api/state");
        Assert.AreEqual("/api/state", server.Requests[0].Target);

        // 提示里要带解冻时间（UI 要显示"最早何时可能解冻"）
        StringAssert.Contains(outcome.Message, "冻结");
        StringAssert.Contains(outcome.Message, "2026-11-09 12:00");
        Assert.AreEqual(TimeSpan.Zero, outcome.Elapsed);
    }

    [TestMethod]
    public async Task AC4_frozen_without_an_until_time_still_skips()
    {
        using var temp = new TempRoot("freeze-no-until");
        var bytes = TestPackages.Bytes(256, 'N');
        var package = TestPackages.Package(bytes);
        var stateJson = StateJson(StateWith(
            new FreezeStatus(true, UntilUtc: null),
            package,
            serverTime: DateTimeOffset.UnixEpoch));

        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(stateJson));

        var installer = new CmdFakeInstaller(temp.Root, exitCode: 0);
        var byteSource = new FakeByteSource(bytes);
        var service = new ProgramInstallService(
            TestProbes.From(new DelegateVersionReader(() => null)),
            new ProgramPackageCache(new InstallerCache(temp.Combine("cache")), byteSource),
            new FakeProcessChecker(),
            installer);

        using var api = new ApiClient(server.BaseAddress, "token");
        var outcome = await service.EnsureRecommendedInstalledAsync(api);

        Assert.AreEqual(ProgramInstallStatus.Skipped, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.Frozen, outcome.Reason, "没给 until_utc 也仍然是冻结");
        Assert.AreEqual(0, byteSource.Calls);
        Assert.AreEqual(0, installer.CallCount);
        StringAssert.Contains(outcome.Message, "未给出解冻时间");
    }

    [TestMethod]
    public async Task AC4_not_frozen_does_not_block_the_normal_install_path()
    {
        // 反向保险：门禁不能宽到把正常安装也挡了
        using var temp = new TempRoot("freeze-inactive");
        var bytes = TestPackages.Bytes(1024, 'P');
        var package = TestPackages.Package(bytes);
        var stateJson = StateJson(StateWith(freeze: null, package, serverTime: DateTimeOffset.UnixEpoch));

        using var server = new LoopbackHttpServer(request => request.Target switch
        {
            "/api/state" => CannedResponse.Ok(stateJson),
            _ when request.Target.Contains("/download", StringComparison.Ordinal)
                => CannedResponse.Ok(Encoding.ASCII.GetString(bytes)),
            _ => CannedResponse.Status(404, "{\"error\":\"not found\"}"),
        });

        var installer = new CmdFakeInstaller(temp.Root, exitCode: 1223);
        using var byteSource = new HttpProgramPackageSource(server.BaseAddress, "token");
        var versionReader = new DelegateVersionReader(() => File.Exists(installer.MarkerPath)
            ? new N1mmVersion(1, 0, 11469, 0)
            : new N1mmVersion(1, 0, 10715, 0));

        var service = new ProgramInstallService(
            TestProbes.From(versionReader),
            new ProgramPackageCache(new InstallerCache(temp.Combine("cache")), byteSource),
            new FakeProcessChecker(),
            installer);

        using var api = new ApiClient(server.BaseAddress, "token");
        var outcome = await service.EnsureRecommendedInstalledAsync(api);

        Assert.AreEqual(ProgramInstallStatus.Succeeded, outcome.Status, outcome.Describe());
        Assert.IsTrue(installer.Ran, "不冻结时必须照常安装");
    }

    // ---------- T14 C2：不存在绕过冻结闸门的公开入口 ----------

    /// <summary>
    /// T14 C2（AC1/AC2）：冻结闸门只挂在 <see cref="ProgramInstallService.EnsureRecommendedInstalledAsync"/>。
    /// 直调 <c>EnsureInstalledAsync</c> 就等于跳过 D13 —— 所以它必须**不再公开**，
    /// 且公开面里不许出现第二个能触发安装链的方法。
    ///
    /// 这条用例是反射断言，不是行为断言：它锁的是"能不能写出这行调用"，而不是"调了会怎样"。
    /// </summary>
    [TestMethod]
    public void AC2_the_freeze_gate_has_no_public_bypass()
    {
        var type = typeof(ProgramInstallService);

        var direct = type.GetMethod(
            "EnsureInstalledAsync",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            types: new[] { typeof(PackageRef), typeof(CancellationToken) },
            modifiers: null);

        Assert.IsNotNull(direct, "C2：直调入口必须仍然存在（只是不再对 src/Client 之外公开）");
        Assert.IsFalse(
            direct!.IsPublic,
            "C2：EnsureInstalledAsync 不得再是 public —— public 面里的它没有冻结闸门，直调即绕过 D13");
        Assert.IsTrue(
            direct.IsAssembly,
            "C2：应为 internal（Assembly 可见性）；测试经 InternalsVisibleTo 仍可调，产品代码不行");

        // 唯一公开的安装入口必须就是带闸门的那个：凡是返回安装结局的 public 实例方法都得消失
        var publicInstallEntries = type
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => method.ReturnType == typeof(Task<ProgramInstallOutcome>))
            .Select(method => method.Name)
            .ToArray();

        CollectionAssert.AreEquivalent(
            new[] { nameof(ProgramInstallService.EnsureRecommendedInstalledAsync) },
            publicInstallEntries,
            "C2：公开面里只能有带冻结闸门的那一个安装入口；多一个就是一条绕过路径");
    }

    // ---------- AC5：本机更高 → 永不自动降级（锁住 T4 的既有行为，T6 不改它） ----------

    [TestMethod]
    public async Task AC5_local_newer_than_recommended_is_never_downgraded_automatically()
    {
        using var temp = new TempRoot("freeze-ac5");
        var bytes = TestPackages.Bytes(256, 'D');

        // 推荐版更旧 = 服务器在让人降级
        var recommended = TestPackages.Package(bytes, version: "1.0.10715");
        var stateJson = StateJson(StateWith(
            freeze: null,
            recommended,
            serverTime: DateTimeOffset.UnixEpoch));

        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(stateJson));

        var installer = new CmdFakeInstaller(temp.Root, exitCode: 0);
        var byteSource = new FakeByteSource(bytes);
        var service = new ProgramInstallService(
            TestProbes.From(new DelegateVersionReader(() => new N1mmVersion(1, 0, 11469, 0))), // 本机更新
            new ProgramPackageCache(new InstallerCache(temp.Combine("cache")), byteSource),
            new FakeProcessChecker(),
            installer);

        using var api = new ApiClient(server.BaseAddress, "token");
        var outcome = await service.EnsureRecommendedInstalledAsync(api);

        Assert.AreEqual(ProgramInstallStatus.Skipped, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.NewerVersionRequiresConfirmation, outcome.Reason, "D12：降级要人确认");
        StringAssert.Contains(outcome.Message, "降级需人工确认");

        Assert.AreEqual(0, byteSource.Calls, "没授权降级时连包都不许下（AC5）");
        Assert.AreEqual(0, installer.CallCount, "更不许自动降级安装（AC5）");
        Assert.IsFalse(installer.Ran, "安装器跑过就等于自动降级了");
        Assert.AreEqual(new N1mmVersion(1, 0, 11469, 0), outcome.VersionBefore, "本机版本一动不动");
        Assert.AreEqual(new N1mmVersion(1, 0, 11469, 0), outcome.VersionAfter);
    }
}
