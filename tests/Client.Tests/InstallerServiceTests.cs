using System.Text;
using System.Text.Json;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// 安装链编排（T4 五条 AC 的判定处）。
///
/// 其中 **AC1+AC2+AC3 一条用例端到端串联**：真 <see cref="ApiClient"/> 拉 <c>/api/state</c>
/// → 真 HTTP 下载 → 真 sha256 校验 → 真 <c>.cmd</c> 假安装器以 **1223** 退出 → 版本 reader 因标记文件而改变
/// → 判成功。也就是说"退出码会说谎"这件事在测试里是**真观测**，不是 mock 常量。
///
/// 铁律仍是最重要的断言：<c>AC3_zero_exit_code_but_version_unchanged_is_a_failure</c>
/// 把"退出码 0 却不代表成功"钉死 —— 两个方向都红，谁把判据改回退出码就一定会听见响。
/// </summary>
[TestClass]
public sealed class InstallerServiceTests
{
    private static ProgramInstallService BuildService(
        TempRoot temp,
        IInstalledVersionReader versionReader,
        IPackageByteSource byteSource,
        IN1mmProcessChecker processChecker,
        IInstallerProcessRunner installerRunner,
        out InstallerCache cache)
    {
        cache = new InstallerCache(temp.Combine("cache"));
        var packageCache = new ProgramPackageCache(cache, byteSource);
        return new ProgramInstallService(TestProbes.From(versionReader), packageCache, processChecker, installerRunner);
    }

    // ---------- AC1 + AC2 + AC3：端到端（/api/state → 下载 → 校验 → /S → 复查版本） ----------

    [TestMethod]
    public async Task AC1_AC2_AC3_state_to_download_to_install_to_reversion_end_to_end()
    {
        using var temp = new TempRoot("e2e");
        var bytes = TestPackages.Bytes(2048, 'P');
        var packageId = Guid.NewGuid();
        var package = new PackageRef(packageId, TestPackages.NewVersion, TestPackages.Sha256(bytes), bytes.Length);
        var state = new CompositionState(
            package,
            null,
            [],
            null,
            UploadsEnabled: true,
            ServerTimeUtc: DateTimeOffset.UnixEpoch);
        var stateJson = JsonSerializer.Serialize(state, ClubJson.Options);

        using var server = new LoopbackHttpServer(request => request.Target switch
        {
            "/api/state" => CannedResponse.Ok(stateJson),
            _ when request.Target.Contains("/download", StringComparison.Ordinal)
                => CannedResponse.Ok(Encoding.ASCII.GetString(bytes)),
            _ => CannedResponse.Status(404, "{\"error\":\"not found\"}"),
        });

        var installer = new CmdFakeInstaller(temp.Root, exitCode: 1223);
        using var byteSource = new HttpProgramPackageSource(server.BaseAddress, "token-e2e");
        var versionReader = new DelegateVersionReader(() => File.Exists(installer.MarkerPath)
            ? new N1mmVersion(1, 0, 11469, 0)
            : new N1mmVersion(1, 0, 10715, 0));

        var service = BuildService(temp, versionReader, byteSource, new FakeProcessChecker(), installer, out var cache);

        using var api = new ApiClient(server.BaseAddress, "token-e2e");
        var outcome = await service.EnsureRecommendedInstalledAsync(api);

        Assert.AreEqual(ProgramInstallStatus.Succeeded, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.InstalledVersionConfirmed, outcome.Reason);
        Assert.IsTrue(outcome.IsSuccess);
        Assert.AreEqual(new N1mmVersion(1, 0, 10715, 0), outcome.VersionBefore);
        Assert.AreEqual(new N1mmVersion(1, 0, 11469, 0), outcome.VersionAfter);
        Assert.AreEqual(1223, outcome.InstallerExitCode, "退出码必须被记录（诊断用）");
        Assert.IsTrue(installer.Ran, "假安装器必须真的跑过");

        // AC1：落到 %LOCALAPPDATA%\ClubN1MM\cache\<sha256>.exe 这个形状（这里是注入的等价目录）
        Assert.AreEqual(cache.PathForSha256(package.Sha256), outcome.CachePath);
        Assert.AreEqual(package.Sha256 + ".exe", Path.GetFileName(outcome.CachePath));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(outcome.CachePath!), "缓存文件就是下载到的字节");

        // AC3：/S 真的传给了安装器，且交给它的正是校验过的缓存路径
        Assert.AreEqual(1, installer.CallCount);
        Assert.AreEqual(outcome.CachePath, installer.Calls[0].Path);
        Assert.AreEqual("/S", installer.Calls[0].Arguments);
        StringAssert.Contains(File.ReadAllText(installer.MarkerPath), "args=/S");

        // /api/state 与下载都带设备令牌（D11）
        Assert.IsTrue(server.Requests.Any(r => r.Target == "/api/state" && r.Header("Authorization") == "Bearer token-e2e"));
        Assert.IsTrue(server.Requests.Any(r => r.Target.Contains("/download", StringComparison.Ordinal)
                                               && r.Header("Authorization") == "Bearer token-e2e"));
    }

    // ---------- AC2：校验不符绝不进安装 ----------

    [TestMethod]
    public async Task AC2_hash_mismatch_stops_before_the_installer()
    {
        using var temp = new TempRoot("hash");
        var declared = TestPackages.Bytes(1024, 'A');
        var served = TestPackages.Bytes(1024, 'B');
        var package = TestPackages.Package(declared);
        var installer = new CmdFakeInstaller(temp.Root);
        var source = new FakeByteSource(served);

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => new N1mmVersion(1, 0, 10715, 0)),
            source,
            new FakeProcessChecker(),
            installer,
            out var cache);

        var outcome = await service.EnsureInstalledAsync(package);

        Assert.IsTrue(outcome.IsFailure);
        Assert.AreEqual(ProgramInstallReason.HashMismatch, outcome.Reason, outcome.Describe());
        Assert.AreEqual(0, installer.CallCount, "校验不符时安装器连被调都不该被调");
        Assert.IsFalse(installer.Ran);
        Assert.IsFalse(File.Exists(cache.PathForSha256(package.Sha256)));
        StringAssert.Contains(outcome.Message, "旧版仍可用");
    }

    // ---------- AC3：唯一判据是版本，两个方向都要红 ----------

    [TestMethod]
    public async Task AC3_zero_exit_code_but_version_unchanged_is_a_failure()
    {
        using var temp = new TempRoot("exit0");
        var bytes = TestPackages.Bytes(512);
        var package = TestPackages.Package(bytes);
        var installer = new CmdFakeInstaller(temp.Root, exitCode: 0);

        var service = BuildService(
            temp,
            // 版本恒定 = 装了也没变（安装器跑了、也退出了、退出码还很好看）
            new DelegateVersionReader(() => new N1mmVersion(1, 0, 10715, 0)),
            new FakeByteSource(bytes),
            new FakeProcessChecker(),
            installer,
            out _);

        var outcome = await service.EnsureInstalledAsync(package);

        Assert.AreEqual(ProgramInstallStatus.Failed, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.VersionNotChanged, outcome.Reason);
        Assert.AreEqual(0, outcome.InstallerExitCode, "退出码 0 仍要如实记录");
        Assert.IsTrue(installer.Ran, "安装器确实跑了 —— 只是没生效");
        Assert.AreEqual(new N1mmVersion(1, 0, 10715, 0), outcome.VersionAfter);
        StringAssert.Contains(outcome.Message, "旧版仍可用", "AC4：失败要告诉用户旧版还能用");
        StringAssert.Contains(outcome.Message, "退出码 0", "AC4：退出码要报给 UI");
    }

    [TestMethod]
    public async Task AC3_exit_code_1223_with_version_changed_is_a_success()
    {
        using var temp = new TempRoot("exit1223");
        var bytes = TestPackages.Bytes(512);
        var package = TestPackages.Package(bytes);
        var installer = new CmdFakeInstaller(temp.Root, exitCode: 1223);

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => File.Exists(installer.MarkerPath)
                ? new N1mmVersion(1, 0, 11469, 0)
                : new N1mmVersion(1, 0, 10715, 0)),
            new FakeByteSource(bytes),
            new FakeProcessChecker(),
            installer,
            out _);

        var outcome = await service.EnsureInstalledAsync(package);

        Assert.AreEqual(ProgramInstallStatus.Succeeded, outcome.Status, outcome.Describe());
        Assert.AreEqual(1223, outcome.InstallerExitCode);
        StringAssert.Contains(outcome.Message, "1223");
        StringAssert.Contains(outcome.Message, "仅诊断");
    }

    // ---------- AC4：失败时旧版可用 + 报原因 ----------

    [TestMethod]
    public async Task AC4_installer_that_cannot_launch_is_reported_without_an_exit_code()
    {
        using var temp = new TempRoot("nolaunch");
        var bytes = TestPackages.Bytes(256);
        var package = TestPackages.Package(bytes);
        var installer = new NeverLaunchesInstaller();

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => new N1mmVersion(1, 0, 10715, 0)),
            new FakeByteSource(bytes),
            new FakeProcessChecker(),
            installer,
            out _);

        var outcome = await service.EnsureInstalledAsync(package);

        Assert.IsTrue(outcome.IsFailure);
        Assert.AreEqual(ProgramInstallReason.InstallerLaunchFailed, outcome.Reason, outcome.Describe());
        Assert.IsNull(outcome.InstallerExitCode, "没起来就没有退出码");
        StringAssert.Contains(outcome.Message, "安装器未能启动");
        StringAssert.Contains(outcome.Message, "旧版仍可用");
        Assert.AreEqual(new N1mmVersion(1, 0, 10715, 0), outcome.VersionAfter);
    }

    [TestMethod]
    public async Task AC4_n1mm_running_aborts_before_download_and_install()
    {
        using var temp = new TempRoot("running");
        var bytes = TestPackages.Bytes(256);
        var package = TestPackages.Package(bytes);
        var installer = new CmdFakeInstaller(temp.Root);
        var source = new FakeByteSource(bytes);

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => new N1mmVersion(1, 0, 10715, 0)),
            source,
            new FakeProcessChecker { Running = "N1MMLogger.net" },
            installer,
            out _);

        var outcome = await service.EnsureInstalledAsync(package);

        Assert.IsTrue(outcome.IsFailure);
        Assert.AreEqual(ProgramInstallReason.N1mmRunning, outcome.Reason, outcome.Describe());
        Assert.AreEqual(0, source.Calls, "N1MM 在跑时不该先下载");
        Assert.AreEqual(0, installer.CallCount);
        StringAssert.Contains(outcome.Message, "N1MMLogger.net");
    }

    // ---------- AC5：幂等 ----------

    [TestMethod]
    public async Task AC5_same_version_second_trigger_does_not_install_again()
    {
        using var temp = new TempRoot("idem");
        var bytes = TestPackages.Bytes(512);
        var package = TestPackages.Package(bytes);
        var installer = new CmdFakeInstaller(temp.Root, exitCode: 1223);

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => File.Exists(installer.MarkerPath)
                ? new N1mmVersion(1, 0, 11469, 0)
                : new N1mmVersion(1, 0, 10715, 0)),
            new FakeByteSource(bytes),
            new FakeProcessChecker(),
            installer,
            out _);

        var first = await service.EnsureInstalledAsync(package);
        var second = await service.EnsureInstalledAsync(package);
        var third = await service.EnsureInstalledAsync(package);

        Assert.AreEqual(ProgramInstallStatus.Succeeded, first.Status, first.Describe());
        Assert.AreEqual(ProgramInstallStatus.Skipped, second.Status, second.Describe());
        Assert.AreEqual(ProgramInstallReason.AlreadyAtRecommended, second.Reason);
        StringAssert.Contains(second.Message, "无需安装");
        Assert.AreEqual(ProgramInstallStatus.Skipped, third.Status);
        Assert.AreEqual(1, installer.CallCount, "同版本重复触发只允许装一次");
    }

    [TestMethod]
    public async Task AC5_concurrent_trigger_returns_busy_and_still_installs_exactly_once()
    {
        using var temp = new TempRoot("busy");
        var bytes = TestPackages.Bytes(512);
        var package = TestPackages.Package(bytes);
        var gate = new GatedInstallerRunner();
        var reader = new MutableVersionReader(new N1mmVersion(1, 0, 10715, 0));

        var service = BuildService(
            temp,
            reader,
            new FakeByteSource(bytes),
            new FakeProcessChecker(),
            gate,
            out _);

        var firstRun = service.EnsureInstalledAsync(package);
        await gate.Entered;

        // 安装进行中再触发一次：必须立刻返回 Busy，而不是排队第二次安装
        var second = await service.EnsureInstalledAsync(package);

        Assert.AreEqual(ProgramInstallStatus.Busy, second.Status, second.Describe());
        Assert.AreEqual(ProgramInstallReason.AlreadyInProgress, second.Reason);

        // 让"安装"生效后放行
        reader.Value = new N1mmVersion(1, 0, 11469, 0);
        gate.Release();
        var first = await firstRun;

        Assert.AreEqual(ProgramInstallStatus.Succeeded, first.Status, first.Describe());
        Assert.AreEqual(1, gate.CallCount, "并发触发也只能装一次");
    }

    [TestMethod]
    public async Task AC5_already_at_recommended_version_skips_download_and_installer()
    {
        using var temp = new TempRoot("idem-none");
        var bytes = TestPackages.Bytes(512);
        var package = TestPackages.Package(bytes);
        var installer = new CmdFakeInstaller(temp.Root);
        var source = new FakeByteSource(bytes);

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => new N1mmVersion(1, 0, 11469, 0)),
            source,
            new FakeProcessChecker(),
            installer,
            out _);

        var outcome = await service.EnsureInstalledAsync(package);

        Assert.AreEqual(ProgramInstallStatus.Skipped, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.AlreadyAtRecommended, outcome.Reason);
        Assert.AreEqual(0, source.Calls, "已是推荐版就不该下载");
        Assert.AreEqual(0, installer.CallCount);
        Assert.AreEqual(new N1mmVersion(1, 0, 11469, 0), outcome.VersionBefore);
        Assert.AreEqual(new N1mmVersion(1, 0, 11469, 0), outcome.VersionAfter);
    }

    // ---------- D12 / 未钉推荐版 / 非法版本串 ----------

    [TestMethod]
    public async Task D12_local_newer_than_recommended_is_not_downgraded_automatically()
    {
        using var temp = new TempRoot("downgrade");
        var bytes = TestPackages.Bytes(256);
        var package = TestPackages.Package(bytes, version: "1.0.10715"); // 推荐版更旧
        var installer = new CmdFakeInstaller(temp.Root);
        var source = new FakeByteSource(bytes);

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => new N1mmVersion(1, 0, 11469, 0)), // 本机更新
            source,
            new FakeProcessChecker(),
            installer,
            out _);

        var outcome = await service.EnsureInstalledAsync(package);

        Assert.AreEqual(ProgramInstallStatus.Skipped, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.NewerVersionRequiresConfirmation, outcome.Reason);
        StringAssert.Contains(outcome.Message, "降级需人工确认");
        Assert.AreEqual(0, source.Calls, "没授权时连包都不该下");
        Assert.AreEqual(0, installer.CallCount);
    }

    [TestMethod]
    public async Task No_recommended_program_from_state_skips_without_touching_anything()
    {
        using var temp = new TempRoot("nopin");
        var state = new CompositionState(
            null,
            null,
            [],
            null,
            UploadsEnabled: false,
            ServerTimeUtc: DateTimeOffset.UnixEpoch);
        var stateJson = JsonSerializer.Serialize(state, ClubJson.Options);

        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(stateJson));
        using var source = new HttpProgramPackageSource(server.BaseAddress, "token");
        var installer = new CmdFakeInstaller(temp.Root);

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => null),
            source,
            new FakeProcessChecker(),
            installer,
            out _);

        using var api = new ApiClient(server.BaseAddress, "token");
        var outcome = await service.EnsureRecommendedInstalledAsync(api);

        Assert.AreEqual(ProgramInstallStatus.Skipped, outcome.Status, outcome.Describe());
        Assert.AreEqual(ProgramInstallReason.NoRecommendedProgram, outcome.Reason);
        Assert.AreEqual(0, installer.CallCount);
        Assert.AreEqual(1, server.Requests.Count, "只该拉一次 /api/state");
    }

    [TestMethod]
    public async Task Invalid_version_string_fails_without_downloading_or_installing()
    {
        using var temp = new TempRoot("badversion");
        var bytes = TestPackages.Bytes(256);
        var package = new PackageRef(Guid.NewGuid(), "vNext", TestPackages.Sha256(bytes), bytes.Length);
        var installer = new CmdFakeInstaller(temp.Root);
        var source = new FakeByteSource(bytes);

        var service = BuildService(
            temp,
            new DelegateVersionReader(() => null),
            source,
            new FakeProcessChecker(),
            installer,
            out _);

        var outcome = await service.EnsureInstalledAsync(package);

        Assert.IsTrue(outcome.IsFailure);
        Assert.AreEqual(ProgramInstallReason.InvalidPackageVersion, outcome.Reason, outcome.Describe());
        Assert.AreEqual(0, source.Calls);
        Assert.AreEqual(0, installer.CallCount);
    }
}
