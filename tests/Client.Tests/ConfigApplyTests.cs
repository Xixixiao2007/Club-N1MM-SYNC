using System.Text;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Config;
using ClubN1MM.Client.Installer;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// C11 —— 配置包下载 + 合成接线的逐 AC 判定（票：<c>tickets/C11-config-package-wiring.md</c>）。
///
/// <para>对端是<b>真</b> <see cref="LoopbackHttpServer"/>（真 TCP + 真 HTTP/1.1 报文 + 真 <see cref="ApiClient"/>），
/// 合成器是<b>真</b> <see cref="ConfigSynthesisService"/>（T5 已 28 条用例钉住，本票不 mock 它）。
/// 只有进程检查 / UserDir 定位 / 文件系统是注入的假件 —— 这样"拒绝时一个字节都没动"是可证的。</para>
///
/// <para>⚠ 铁律：不读真注册表、不碰真实 N1MM ini、不启停 N1MM 进程、不打外网。</para>
///
/// <para>为什么包体用 <c>CannedResponse.Ok(text)</c> 发：这个回环服务器只发字符串体，而
/// <c>InstallerPackageCacheTests</c> / <c>FreezeGateTests</c> 早已用它发二进制字节（ASCII 往返），
/// 下载端只看字节不看 Content-Type。照既有先例办，比为一个测试改共用测试件更小。</para>
/// </summary>
[TestClass]
public sealed class ConfigApplyTests
{
    /// <summary>注入时钟：第二次合成会顺延备份名，固定值让断言与时区/秒边界无关。</summary>
    private static readonly DateTime FixedNow = new(2026, 11, 3, 12, 0, 0);

    // ---------------------------------------------------------------- AC1

    [TestMethod]
    public async Task AC1_download_streams_to_disk_and_verifies_against_the_given_snapshot_sha256()
    {
        using var root = new ConfigTempRoot();
        var sharedText = ConfigIniText.Shared();
        var bytes = Encoding.UTF8.GetBytes(sharedText);
        var sha = TestPackages.Sha256(bytes);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, sha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");

        var destination = root.Combine("club-shared.ini");

        // C21：入参是调用方从**它刚读到的那次** /api/state 里挑出的 option（同一快照），不是裸 packageId
        await api.DownloadConfigPackageAsync(Package(packageId, sha), destination);

        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(destination), "落盘字节必须与服务器正文一致");

        // 期望值仍是"服务器声明的 sha256"（configs[].sha256），只是那次读取由调用方做、快照递下来
        Assert.AreEqual(1, server.Requests.Count, "C21：下载配置包只有一次往返（/download）；读 state 已上移给调用方");
        Assert.AreEqual($"/api/packages/{packageId:D}/download", server.Requests[0].Target);
        Assert.AreEqual("Bearer token-c11", server.Requests[0].Header("Authorization"), "下载必须带设备令牌（D11）");
        Assert.AreEqual(0, server.Requests.Count(r => r.Target == "/api/state"),
            "C21：下载层不许再自己发 /api/state（否则一个周期又会读出 3 次状态）");
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.part").Length, "成功路径不得残留临时文件");
    }

    // ---------------------------------------------------------------- AC2

    [TestMethod]
    public async Task AC2_apply_downloads_then_synthesizes_and_reports_applied()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var sharedText = ConfigIniText.Shared();
        var sha = Sha(sharedText);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, sha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");
        var service = BuildService(api, layout.UserDirectory, root.Combine("cache"));

        var outcome = await service.ApplyAsync(Package(packageId, sha));

        Assert.AreEqual(ConfigApplyStatus.Applied, outcome.Status, outcome.Message);
        Assert.IsFalse(outcome.FromCache, "首次应用必须真的下载，不是缓存命中");
        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Synthesis?.Status, outcome.Message);
        Assert.IsTrue(File.Exists(outcome.SharedIniPath), "共享层应落在缓存目录里：" + outcome.SharedIniPath);

        // 共享层生效 + 个人项不丢（D6/D7 的那句话）
        var text = File.ReadAllText(layout.LocalIniPath);
        StringAssert.Contains(text, "Contest Type=CN-CLUB", text);
        StringAssert.Contains(text, "Operator=" + ConfigIniText.PersonalOperator, text);
    }

    [TestMethod]
    public async Task AC2_apply_refuses_when_user_dir_is_not_installed()
    {
        using var root = new ConfigTempRoot();
        var missingUserDir = root.Combine("no-n1mm-here"); // 刻意不创建
        var cacheRoot = root.Combine("cache");
        var sha = Sha(ConfigIniText.Shared());

        using var server = PackageServer(Guid.NewGuid(), sha, ConfigIniText.Shared());
        using var api = new ApiClient(server.BaseAddress, "token-c11");
        var service = BuildService(api, missingUserDir, cacheRoot);

        var outcome = await service.ApplyAsync(Package(Guid.NewGuid(), sha));

        Assert.AreEqual(ConfigApplyStatus.RefusedNotInstalled, outcome.Status, outcome.Message);
        Assert.AreEqual(0, server.Requests.Count, "没装 N1MM 就不该下载");
        Assert.IsFalse(Directory.Exists(cacheRoot), "被拒绝时连缓存目录都不该被创建");
    }

    [TestMethod]
    public async Task AC2_apply_maps_synthesis_refusal_to_refused_synthesis_with_reason()
    {
        using var root = new ConfigTempRoot();

        // 本机 ini 一个白名单键都没有 = **本机首运行骨架**的形状（真机就是这个结局，属预期）
        const string FirstRunSkeleton = "[Foo]\r\nBar=1\r\n";
        var layout = new ConfigLayout(root, localText: FirstRunSkeleton);
        var sharedText = ConfigIniText.Shared();
        var sha = Sha(sharedText);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, sha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");
        var service = BuildService(api, layout.UserDirectory, root.Combine("cache"));

        var outcome = await service.ApplyAsync(Package(packageId, sha));

        Assert.AreEqual(ConfigApplyStatus.RefusedSynthesis, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisReason.WhitelistNotMatched, outcome.SynthesisReason, "拒绝必须带原因");
        StringAssert.Contains(outcome.Synthesis!.Message, "白名单", outcome.Message);
        Assert.AreEqual(FirstRunSkeleton, File.ReadAllText(layout.LocalIniPath), "拒绝时原 ini 一字不动");
    }

    [TestMethod]
    public async Task AC2_apply_maps_synthesis_write_failure_to_failed_synthesis()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var sharedText = ConfigIniText.Shared();
        var sha = Sha(sharedText);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, sha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");

        // 替换步骤注入 IOException：合成器会返回 Failed/WriteFailed（T5 已有该路径）
        var files = new TrackingConfigFileSystem { FailOnReplace = true };
        var service = BuildService(api, layout.UserDirectory, root.Combine("cache"), files);

        var outcome = await service.ApplyAsync(Package(packageId, sha));

        Assert.AreEqual(ConfigApplyStatus.FailedSynthesis, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisStatus.Failed, outcome.Synthesis?.Status);
        StringAssert.Contains(File.ReadAllText(layout.LocalIniPath), "Operator=" + ConfigIniText.PersonalOperator,
            "写失败时原 ini 不得被改动");
    }

    [TestMethod]
    public async Task AC2_apply_maps_http_failure_to_failed_download()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var sha = Sha(ConfigIniText.Shared());
        var packageId = Guid.NewGuid();
        var cacheRoot = root.Combine("cache");

        // 服务层不再回查状态（C21）：唯一那次往返就是 /download，且它 500（"包体文件缺失"的形状）。
        // 这条也让"隐式多读一次 state"无处藏身 —— 有第二次往返就会被下面的目标集合断言抓到。
        using var server = new LoopbackHttpServer(request => request.Target == "/api/state"
            ? CannedResponse.Ok(StateJson(packageId, sha))
            : CannedResponse.Status(500, "{\"error\":\"包体文件缺失\"}"));
        using var api = new ApiClient(server.BaseAddress, "token-c11");
        var service = BuildService(api, layout.UserDirectory, cacheRoot);

        var outcome = await service.ApplyAsync(Package(packageId, sha));

        Assert.AreEqual(ConfigApplyStatus.FailedDownload, outcome.Status, outcome.Message);
        CollectionAssert.AreEqual(
            new[] { $"/api/packages/{packageId:D}/download" },
            server.Requests.Select(request => request.Target).ToArray(),
            "C21：下载失败路径也只许有 /download 这一次往返，不许再读一次 /api/state");
        Assert.AreEqual(0, CountFiles(cacheRoot), "失败路径不得留下半个文件（含 .part）");
    }

    [TestMethod]
    public async Task AC2_apply_maps_cache_failure_to_failed_download()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var sharedText = ConfigIniText.Shared();
        var sha = Sha(sharedText);
        var packageId = Guid.NewGuid();

        // 缓存目录的位置被一个**文件**占着 → Directory.CreateDirectory 抛 IOException（磁盘满/不可写同型）
        var cacheRoot = root.Combine("cache");
        File.WriteAllText(cacheRoot, "not a directory");

        using var server = PackageServer(packageId, sha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");
        var service = BuildService(api, layout.UserDirectory, cacheRoot);

        var before = File.ReadAllBytes(layout.LocalIniPath);
        var outcome = await service.ApplyAsync(Package(packageId, sha));

        Assert.AreEqual(ConfigApplyStatus.FailedDownload, outcome.Status, outcome.Message);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(layout.LocalIniPath), "本机 ini 不得被改动");
    }

    // ---------------------------------------------------------------- AC3

    [TestMethod]
    public async Task AC3_malformed_sha256_is_rejected_without_downloading()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var cacheRoot = root.Combine("cache");

        using var server = new LoopbackHttpServer(_ => CannedResponse.Status(500, "{\"error\":\"不该有人来下载\"}"));
        using var api = new ApiClient(server.BaseAddress, "token-c11");
        var service = BuildService(api, layout.UserDirectory, cacheRoot);

        // 形状不对的 sha256 会被拼进缓存文件名 → 含 .. 就能写到目录外，所以连下载都不许发生
        var outcome = await service.ApplyAsync(new ConfigOption(Guid.NewGuid(), "v3", "evil.ini", "../../escape"));

        Assert.AreEqual(ConfigApplyStatus.FailedChecksum, outcome.Status, outcome.Message);
        Assert.AreEqual(0, server.Requests.Count, "形状校验必须先于任何 HTTP");
        Assert.IsFalse(Directory.Exists(cacheRoot), "拒绝时不得创建缓存目录");
        Assert.AreEqual(0, ConfigFileInspection.BackupFiles(layout.UserDirectory).Length, "不得发生任何合成");
    }

    [TestMethod]
    public async Task AC3_checksum_mismatch_discards_file_and_reports_failed_checksum()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var sharedText = ConfigIniText.Shared();

        // 服务器声明的 sha256 与实际送达的字节**不一致**（模拟被篡改/传输损坏）
        var declaredSha = Sha(sharedText + "\r\n; tampered in transit\r\n");
        var packageId = Guid.NewGuid();
        var cacheRoot = root.Combine("cache");

        using var server = PackageServer(packageId, declaredSha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");
        var service = BuildService(api, layout.UserDirectory, cacheRoot);

        var before = File.ReadAllBytes(layout.LocalIniPath);
        var outcome = await service.ApplyAsync(Package(packageId, declaredSha));

        Assert.AreEqual(ConfigApplyStatus.FailedChecksum, outcome.Status, outcome.Message);

        // "绝不把坏文件交给合成器"的硬证据：本机 ini 逐字节未变、没产生备份
        CollectionAssert.AreEqual(before, File.ReadAllBytes(layout.LocalIniPath), "坏字节到达了合成器");
        Assert.AreEqual(0, ConfigFileInspection.BackupFiles(layout.UserDirectory).Length, "不该发生任何合成");

        // 下载物已丢弃（含临时文件）
        Assert.AreEqual(0, CountFiles(cacheRoot), "校验失败必须丢弃下载物");
        Assert.AreEqual(1, server.Requests.Count,
            "C21：校验失败就该停在这里（只有 /download 一次往返），不重试、不再读一次状态");
    }

    // ---------------------------------------------------------------- AC4

    [TestMethod]
    public async Task AC4_running_n1mm_refuses_before_download_and_touches_nothing()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var sharedText = ConfigIniText.Shared();
        var sha = Sha(sharedText);
        var packageId = Guid.NewGuid();
        var cacheRoot = root.Combine("cache");

        using var server = PackageServer(packageId, sha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");

        var checker = new FakeProcessChecker { Running = "N1MMLogger.net" };

        // RejectMutations：服务层只要敢动一次磁盘，测试就会炸（不是"返回失败"，是抛出）
        var files = new TrackingConfigFileSystem { RejectMutations = true };
        var service = BuildService(api, layout.UserDirectory, cacheRoot, files, checker);

        var before = File.ReadAllBytes(layout.LocalIniPath);
        var outcome = await service.ApplyAsync(Package(packageId, sha));

        Assert.AreEqual(ConfigApplyStatus.RefusedN1mmRunning, outcome.Status, outcome.Message);
        Assert.AreEqual(0, server.Requests.Count, "运行中拒绝必须排在下载**之前**（AC4：不得先写盘再判定）");
        Assert.AreEqual(0, files.Mutations.Count, "拒绝时不得有任何写/替换/删除");
        Assert.IsFalse(Directory.Exists(cacheRoot), "拒绝时不得创建缓存目录");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(layout.LocalIniPath), "本机 ini 不得被改动");
    }

    // ---------------------------------------------------------------- AC5

    [TestMethod]
    public async Task AC5_second_apply_with_same_sha256_sends_no_http()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var sharedText = ConfigIniText.Shared();
        var sha = Sha(sharedText);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, sha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");
        var service = BuildService(api, layout.UserDirectory, root.Combine("cache"));

        var first = await service.ApplyAsync(Package(packageId, sha));
        Assert.AreEqual(ConfigApplyStatus.Applied, first.Status, first.Message);
        Assert.IsFalse(first.FromCache);

        var requestsAfterFirst = server.Requests.Count;
        Assert.AreEqual(1, requestsAfterFirst,
            "第一次应用应恰好一次 /download（C21：不再有那次内部 /api/state 往返）");

        var second = await service.ApplyAsync(Package(packageId, sha));

        Assert.AreEqual(ConfigApplyStatus.Applied, second.Status, second.Message);
        Assert.IsTrue(second.FromCache, "第二次必须走磁盘缓存");
        Assert.AreEqual(requestsAfterFirst, server.Requests.Count,
            "同一 sha256 的第二次调用不得再发任何 HTTP 请求");
    }

    // ---------------------------------------------------------------- AC6

    [TestMethod]
    public async Task AC6_checksum_failure_leaves_no_partial_file()
    {
        using var root = new ConfigTempRoot();
        var sharedText = ConfigIniText.Shared();
        var declaredSha = Sha(sharedText + "\r\n; tampered\r\n");
        var packageId = Guid.NewGuid();
        var destination = root.Combine("club.ini");

        using var server = PackageServer(packageId, declaredSha, sharedText);
        using var api = new ApiClient(server.BaseAddress, "token-c11");

        await Assert.ThrowsExceptionAsync<ConfigPackageChecksumException>(
            () => api.DownloadConfigPackageAsync(Package(packageId, declaredSha), destination));

        Assert.IsFalse(File.Exists(destination), "校验不过的文件绝不许出现在目标路径上");
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.part").Length, "临时文件必须被清理");
    }

    // ---------------------------------------------------------------- AC7

    [TestMethod]
    public void AC7_outcome_vocabulary_is_exactly_the_seven_ticket_outcomes()
    {
        // AC7 = AC1–AC6 各有用例覆盖（见上）；这条把**结局词汇**钉成契约：
        // 改名/删值会红，因为 --check 与 UI 会按这些值分支（与 ProgramInstallOutcome 同纪律）。
        var expected = new[]
        {
            "Applied",
            "RefusedNotInstalled",
            "RefusedN1mmRunning",
            "RefusedSynthesis",
            "FailedDownload",
            "FailedChecksum",
            "FailedSynthesis",
        };

        CollectionAssert.AreEquivalent(expected, Enum.GetNames<ConfigApplyStatus>());
    }

    // ---------------------------------------------------------------- helpers

    private static ConfigApplyService BuildService(
        ApiClient api,
        string userDirectory,
        string cacheRoot,
        IConfigFileSystem? files = null,
        FakeProcessChecker? checker = null)
    {
        var processChecker = checker ?? new FakeProcessChecker();
        var locator = ConfigLocators.For(userDirectory);

        var synthesizer = new ConfigSynthesisService(
            processChecker,
            locator,
            files ?? PhysicalConfigFileSystem.Instance,
            () => FixedNow);

        return new ConfigApplyService(api, synthesizer, processChecker, locator, cacheRoot);
    }

    private static ConfigOption Package(Guid packageId, string sha256)
        => new(packageId, "v3", "club-shared-v3.ini", sha256);

    private static string Sha(string text) => TestPackages.Sha256(Encoding.UTF8.GetBytes(text));

    /// <summary>回环服务器：<c>/api/state</c> 给配置包清单，<c>/download</c> 给包体字节。</summary>
    private static LoopbackHttpServer PackageServer(Guid packageId, string sha256, string packageBody)
        => new(request => request.Target == "/api/state"
            ? CannedResponse.Ok(StateJson(packageId, sha256))
            : request.Target == $"/api/packages/{packageId:D}/download"
                ? CannedResponse.Ok(packageBody)
                : CannedResponse.Status(404, "{\"error\":\"not found\"}"));

    /// <summary>与 <c>src/Shared/Contracts.cs</c> + <c>ClubJson</c> 的 snake_case 形状一致的最小状态。</summary>
    private static string StateJson(Guid packageId, string sha256)
        => $$"""
             {
               "program": null,
               "data": null,
               "configs": [
                 {
                   "package_id": "{{packageId:D}}",
                   "version": "v3",
                   "name": "club-shared-v3.ini",
                   "sha256": "{{sha256}}"
                 }
               ],
               "freeze": null,
               "uploads_enabled": true,
               "server_time_utc": "2026-11-03T12:00:00+00:00"
             }
             """;

    private static int CountFiles(string directory)
        => Directory.Exists(directory) ? Directory.GetFiles(directory).Length : 0;
}
