using System.Net;
using System.Text;
using ClubN1MM.Server;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Endpoints;
using ClubN1MM.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>
/// T11：把 T8 的抓取引擎接到线上 —— DI 注册、管理员触发端点、<c>packages</c> 行、<c>state.files[]</c>。
///
/// <para><b>零外网</b>：抓取目标一律指向本进程内的 <see cref="StubHttpServer"/>；
/// 通过 <see cref="ServerHarness.StartAsync"/> 的 <c>configure</c> 把 stub 的 URL 送进配置、
/// 把 stub 用的 <see cref="HttpClient"/> 注入 DI。</para>
///
/// <para>文件名与校验串的形状取自 R1 实测（<c>wl_cty.dat</c> / <c>MASTER.SCP</c>），只作样例常量。</para>
/// </summary>
[TestClass]
public sealed class DataWiringTests
{
    private const string CtyPath = "/cty/wl_cty.dat";

    private const string ScpPath = "/scp/MASTER.SCP";

    private static readonly byte[] CtyBytes = Encoding.UTF8.GetBytes("""
        # WL_CTY.DAT sample (shape taken from R1 measurement)
        =VER20261023
        Albania:            14:  28:  NA:   42.00:  -20.00:  -1.0:  ZA
        """);

    private static readonly byte[] ScpBytes = Encoding.UTF8.GetBytes("""
        !!Order,1,1
        #
        # Super Check Partial
        # Release 2026.10.30
        #
        """);

    // ---------------------------------------------------------------- AC1

    [TestMethod]
    public async Task Data_package_service_is_registered_as_singleton_with_options()
    {
        await using var stub = StubHttpServer.Start(_ => StubResponse.Ok(CtyBytes));
        await using var harness = await StartWithStubAsync(stub);

        // AC1：单例注册（两次解析必须是同一个实例）
        var first = harness.Services.GetRequiredService<DataPackageService>();
        var second = harness.Services.GetRequiredService<DataPackageService>();
        Assert.AreSame(first, second, "AC1：DataPackageService 必须注册为单例");

        // T8 遗留缺口：DataSourcesRepository 之前根本没注册进 DI
        var firstSources = harness.Services.GetRequiredService<DataSourcesRepository>();
        var secondSources = harness.Services.GetRequiredService<DataSourcesRepository>();
        Assert.AreSame(firstSources, secondSources, "DataSourcesRepository 必须注册为单例（T8 遗留缺口）");

        // AC1：配置来自 ServerOptions（URL 落在从这里取到的那一个对象上）
        var options = harness.Services.GetRequiredService<ServerOptions>();
        Assert.AreSame(options, harness.Services.GetRequiredService<ServerOptions>());
        Assert.AreEqual(stub.BaseUrl + CtyPath, options.DataCtyUrl, "AC1：cty 的 URL 必须来自 ServerOptions");
        Assert.AreEqual(stub.BaseUrl + ScpPath, options.DataScpUrl, "AC1：scp 的 URL 必须来自 ServerOptions");
    }

    // ---------------------------------------------------------------- AC2

    [TestMethod]
    public async Task Refresh_endpoint_is_admin_only_and_reports_both_files()
    {
        await using var stub = StubHttpServer.Start(DefaultHandler());
        await using var harness = await StartWithStubAsync(stub);

        var admin = await harness.EnrollAdminAsync();
        var member = await harness.EnrollAsync(
            await harness.CreateInviteAsync(admin.Token, DeviceRole.Member),
            "member-pc");

        // AC2：仅管理员。成员 403（不是 401：身份有效但权限不够）
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, member.Token))).StatusCode);
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, token: null))).StatusCode);

        // 省略 body = 两份都查
        var response = await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(response);

        CollectionAssert.AreEqual(new[] { "cty", "scp" }, refreshed.Results.Select(item => item.Name).ToArray(),
            "AC2：省略 body 时必须依次检查两份");
        CollectionAssert.AreEqual(new[] { "new", "new" }, refreshed.Results.Select(item => item.Status).ToArray());
        Assert.AreEqual("20261023", refreshed.Results[0].Version);
        Assert.AreEqual("2026.10.30", refreshed.Results[1].Version);
        Assert.AreEqual(ServerHarness.Sha256Hex(CtyBytes), refreshed.Results[0].Sha256);
        Assert.AreEqual(ServerHarness.Sha256Hex(ScpBytes), refreshed.Results[1].Sha256);
        Assert.IsFalse(string.IsNullOrWhiteSpace(refreshed.Results[0].Reason), "AC2：每份结果都要带原因");

        // 抓取确实打到配置的 URL（stub 只收到这两条）
        CollectionAssert.AreEquivalent(
            new[] { CtyPath, ScpPath },
            stub.Requests.Select(request => request.Path).ToArray());
    }

    [TestMethod]
    public async Task Refresh_can_target_a_single_file_and_rejects_unknown_names()
    {
        await using var stub = StubHttpServer.Start(DefaultHandler());
        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();

        var single = await harness.PostJsonAsync(
            RefreshPath,
            new DataRefreshRequest(new[] { "scp" }),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, single.StatusCode);
        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(single);
        Assert.AreEqual(1, refreshed.Results.Count, "AC2：body 指定单份时只查那一份");
        Assert.AreEqual("scp", refreshed.Results[0].Name);
        Assert.AreEqual(ScpPath, stub.Requests.Single().Path);

        var unknown = await harness.PostJsonAsync(
            RefreshPath,
            new DataRefreshRequest(new[] { "cty", "udc" }),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode, "未知数据源名必须是 400，不能静默忽略");
        Assert.AreEqual(1, stub.Requests.Count, "400 的请求不应触发任何抓取");
    }

    [TestMethod]
    public async Task Refresh_reports_unchanged_rejected_and_failed_with_reasons()
    {
        var cty = CtyBytes;
        var scp = ScpBytes;
        var serveFailureForCty = false;

        await using var stub = StubHttpServer.Start(request =>
        {
            if (request.Path != CtyPath)
            {
                return StubResponse.Ok(scp);
            }

            return serveFailureForCty ? StubResponse.Status(500) : StubResponse.Ok(cty);
        });

        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();

        var first = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        CollectionAssert.AreEqual(new[] { "new", "new" }, first.Results.Select(item => item.Status).ToArray());

        // 同内容再来一次：两份都短路成 unchanged（AC3 的 ETag/sha256 短路走的是线上路径）
        var second = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        CollectionAssert.AreEqual(new[] { "unchanged", "unchanged" }, second.Results.Select(item => item.Status).ToArray());
        Assert.AreEqual("20261023", second.Results[0].Version, "未变时仍要回显当前版本");

        // 校验串不过 → rejected（数据问题）
        cty = Encoding.UTF8.GetBytes("upstream served garbage without a version marker\n");
        var rejected = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        Assert.AreEqual("rejected", rejected.Results[0].Status);
        StringAssert.Contains(rejected.Results[0].Reason, "=VER", "拒绝原因要说明期望的校验串");

        // 上游 5xx → failed（网络/HTTP 问题，与 rejected 区分开）
        serveFailureForCty = true;
        var failed = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        Assert.AreEqual("failed", failed.Results[0].Status, "AC2′：failed 必须保留，否则调用方无法区分抓取失败与校验拒绝");
        StringAssert.Contains(failed.Results[0].Reason, "500");
        Assert.AreEqual("unchanged", failed.Results[1].Status, "scp 未受影响，仍是 unchanged");
    }

    // ---------------------------------------------------------------- AC3

    [TestMethod]
    public async Task Refresh_creates_one_data_package_for_the_two_file_unit()
    {
        await using var stub = StubHttpServer.Start(DefaultHandler());
        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();

        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));

        Assert.IsNotNull(refreshed.PackageId, "AC3：两份都入库后必须落一条 kind=data 的包");
        Assert.IsTrue(refreshed.PackageCreated, "第一次组装应当是新建");

        var dataPackages = await DataPackagesAsync(harness, admin.Token);
        Assert.AreEqual(1, dataPackages.Count, "AC3：一个数据包 = 一份分发单元，只能落一条 packages 行");
        var package = dataPackages.Single();
        Assert.AreEqual(refreshed.PackageId, package.Id);
        Assert.AreEqual(PackageKind.Data, package.Kind);
        Assert.AreEqual(PackageState.Draft, package.State, "新抓的包先是草稿，由管理员显式 pin");

        // sha256 是「分发单元」的摘要，不是其中任何一份文件的摘要
        Assert.AreNotEqual(ServerHarness.Sha256Hex(CtyBytes), package.Sha256);
        Assert.AreNotEqual(ServerHarness.Sha256Hex(ScpBytes), package.Sha256);
        Assert.AreEqual(64, package.Sha256.Length);

        Assert.AreEqual((long)(CtyBytes.Length + ScpBytes.Length), package.Size, "包体大小 = 两份之和");
        StringAssert.Contains(package.Version, "20261023");
        StringAssert.Contains(package.Version, "2026.10.30");
        StringAssert.Contains(package.Filename, "wl_cty.dat");
        StringAssert.Contains(package.Filename, "MASTER.SCP");
    }

    [TestMethod]
    public async Task Repeated_refresh_reuses_the_same_data_package()
    {
        await using var stub = StubHttpServer.Start(DefaultHandler());
        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();

        var first = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        var second = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));

        Assert.AreEqual(first.PackageId, second.PackageId, "内容未变时必须命中同一代包");
        Assert.IsFalse(second.PackageCreated, "内容未变时不得新建包");
        Assert.AreEqual(1, (await DataPackagesAsync(harness, admin.Token)).Count);
    }

    /// <summary>
    /// 分发单元不完整（只抓了一份）时**不**落包：`kind=data` 只有一个指针，
    /// 半套数据包会让客户端拿到残缺的分发单元。这条是本票对 AC3 字面的**有意偏离**，见证据。
    /// </summary>
    [TestMethod]
    public async Task Incomplete_unit_does_not_create_a_data_package()
    {
        await using var stub = StubHttpServer.Start(DefaultHandler());
        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();

        var onlyCty = await harness.PostJsonAsync(
            RefreshPath,
            new DataRefreshRequest(new[] { "cty" }),
            admin.Token);
        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(onlyCty);

        Assert.AreEqual("new", refreshed.Results.Single().Status);
        Assert.IsNull(refreshed.PackageId, "另一份还没抓过 → 分发单元不完整 → 不落包");
        Assert.AreEqual(0, (await DataPackagesAsync(harness, admin.Token)).Count);

        // 补齐另一份后才组装；此时 cty 这份已经抓过，所以第二次只需要查 scp
        var completion = await harness.PostJsonAsync(RefreshPath, new DataRefreshRequest(new[] { "scp" }), admin.Token);
        var completed = await ServerHarness.ReadAsync<DataRefreshResponse>(completion);
        Assert.IsNotNull(completed.PackageId, "补齐第二份后必须组装出数据包");
        Assert.AreEqual(1, (await DataPackagesAsync(harness, admin.Token)).Count);
    }

    // ---------------------------------------------------------------- AC4

    [TestMethod]
    public async Task Pinned_data_package_is_visible_in_state_with_files()
    {
        await using var stub = StubHttpServer.Start(DefaultHandler());
        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await harness.EnrollAsync(
            await harness.CreateInviteAsync(admin.Token, DeviceRole.Member),
            "member-pc");

        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        var available = await DataPackagesAsync(harness, admin.Token);
        var package = available.Single(item => item.Id == refreshed.PackageId);

        // pin 前：state.data 必须是 null（AC4 的前置状态，证明"非 null"是 pin 造成的）
        var before = await ServerHarness.ReadAsync<CompositionState>(await harness.GetAsync("/api/state", member.Token));
        Assert.IsNull(before.Data, "pin 之前 data 指针应当还是 null");

        var pin = await harness.PostJsonAsync(
            "/api/admin/pin",
            new PinRequest(PackageKind.Data, package.Id),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, pin.StatusCode);

        var state = await ServerHarness.ReadAsync<CompositionState>(await harness.GetAsync("/api/state", member.Token));
        Assert.IsNotNull(state.Data, "AC4：pin 之后 data 指针必须非 null");
        Assert.AreEqual(package.Id, state.Data!.PackageId);
        Assert.AreEqual(package.Version, state.Data.Version);
        Assert.AreEqual(package.Sha256, state.Data.Sha256);
        Assert.AreEqual(package.Size, state.Data.Size);

        // 顺序现在**是**契约的一部分（PackageRepository.ListFiles 按 filename 排序，C1 的 AC1 已钉住）；
        // 格式也不再是"暂定" —— C1 已把 files[] 收敛成结构化的 PackageFileInfo。这里仍按集合断言（不比较顺序）。
        CollectionAssert.AreEquivalent(
            new[]
            {
                new PackageFileInfo("wl_cty.dat", ServerHarness.Sha256Hex(CtyBytes)),
                new PackageFileInfo("MASTER.SCP", ServerHarness.Sha256Hex(ScpBytes)),
            },
            state.Data.Files.ToArray(),
            "AC4：files[] 每项是 {filename, sha256} 对象（C1 契约）");
    }

    /// <summary>
    /// **本票的看门用例**（Lead 指定）：files[] 必须描述**被 pin 的那一代**，
    /// 而不是 `data_sources` 的实时内容。否则"刷新出新一代"会让客户端
    /// 被告知装 P、却拿到 P2 的字节 —— 与 AC5 要防的是同一类错位。
    /// </summary>
    [TestMethod]
    public async Task Pinned_data_package_keeps_its_own_files_after_a_newer_generation()
    {
        var cty = CtyBytes;
        await using var stub = StubHttpServer.Start(request =>
            request.Path == CtyPath ? StubResponse.Ok(cty) : StubResponse.Ok(ScpBytes));

        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await harness.EnrollAsync(
            await harness.CreateInviteAsync(admin.Token, DeviceRole.Member),
            "member-pc");

        var firstGeneration = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        var pinned = (await DataPackagesAsync(harness, admin.Token)).Single(item => item.Id == firstGeneration.PackageId);
        Assert.AreEqual(HttpStatusCode.OK, (await harness.PostJsonAsync(
            "/api/admin/pin", new PinRequest(PackageKind.Data, pinned.Id), admin.Token)).StatusCode);

        // 上游换了 cty（新版本标记）→ 刷新出新一代数据包
        cty = Encoding.UTF8.GetBytes("""
            # WL_CTY.DAT sample (a newer release)
            =VER20261101
            Albania:            14:  28:  NA:   42.00:  -20.00:  -1.0:  ZA
            """);

        var secondGeneration = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.PostJsonAsync(RefreshPath, new DataRefreshRequest(new[] { "cty" }), admin.Token));
        Assert.IsTrue(secondGeneration.PackageCreated, "内容变化必须落新一代包");
        Assert.AreNotEqual(pinned.Id, secondGeneration.PackageId, "新一代包必须有新的 id");

        var state = await ServerHarness.ReadAsync<CompositionState>(await harness.GetAsync("/api/state", member.Token));

        // 指针仍指向被 pin 的那一代，files[] 也必须还是那一代的内容
        Assert.AreEqual(pinned.Id, state.Data!.PackageId, "刷新不得改变推荐指针（pin 是管理员显式动作）");
        Assert.AreEqual(pinned.Sha256, state.Data.Sha256);
        CollectionAssert.AreEquivalent(
            new[]
            {
                new PackageFileInfo("wl_cty.dat", ServerHarness.Sha256Hex(CtyBytes)),
                new PackageFileInfo("MASTER.SCP", ServerHarness.Sha256Hex(ScpBytes)),
            },
            state.Data.Files.ToArray(),
            "files[] 必须来自被 pin 的那一代包，而不是实时 data_sources");
    }

    // ---------------------------------------------------------------- AC5

    /// <summary>
    /// AC5：校验拒绝**不得**破坏既有推荐版。pin 是管理员的显式动作，抓取路径永远不碰 pointers，
    /// 所以"拒绝 → 旧指针与旧清单原样可用"必须是这条用例守住的。
    /// </summary>
    [TestMethod]
    public async Task Rejected_refresh_keeps_the_pinned_data_package()
    {
        var cty = CtyBytes;
        await using var stub = StubHttpServer.Start(request =>
            request.Path == CtyPath ? StubResponse.Ok(cty) : StubResponse.Ok(ScpBytes));

        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await harness.EnrollAsync(
            await harness.CreateInviteAsync(admin.Token, DeviceRole.Member),
            "member-pc");

        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        var pinned = (await DataPackagesAsync(harness, admin.Token)).Single(item => item.Id == refreshed.PackageId);
        Assert.AreEqual(HttpStatusCode.OK, (await harness.PostJsonAsync(
            "/api/admin/pin", new PinRequest(PackageKind.Data, pinned.Id), admin.Token)).StatusCode);

        // 上游开始发不合规内容 → 拒绝入库
        cty = Encoding.UTF8.GetBytes("garbage without a version marker, upstream is broken\n");
        var rejected = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.PostJsonAsync(RefreshPath, new DataRefreshRequest(new[] { "cty" }), admin.Token));
        Assert.AreEqual("rejected", rejected.Results.Single().Status);
        Assert.IsNull(rejected.PackageId, "拒绝的抓取不产生任何新一代包");

        var afterReject = await ServerHarness.ReadAsync<CompositionState>(await harness.GetAsync("/api/state", member.Token));
        Assert.AreEqual(pinned.Id, afterReject.Data!.PackageId, "AC5：拒绝不得改动推荐指针");
        Assert.AreEqual(pinned.Sha256, afterReject.Data.Sha256);
        CollectionAssert.AreEquivalent(
            new[]
            {
                new PackageFileInfo("wl_cty.dat", ServerHarness.Sha256Hex(CtyBytes)),
                new PackageFileInfo("MASTER.SCP", ServerHarness.Sha256Hex(ScpBytes)),
            },
            afterReject.Data.Files.ToArray(),
            "AC5：拒绝不得改动清单");
        Assert.AreEqual(1, (await DataPackagesAsync(harness, admin.Token)).Count, "AC5：拒绝不得多出包");

        // 再确认 data_sources 也没被污染：上游恢复原内容后应当判为「未变」
        cty = CtyBytes;
        var recovered = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.PostJsonAsync(RefreshPath, new DataRefreshRequest(new[] { "cty" }), admin.Token));
        Assert.AreEqual("unchanged", recovered.Results.Single().Status,
            "AC5：拒绝之后旧版本必须原样可用（内容比对仍等于上次入库的版本）");
    }

    /// <summary>AC5 的另一半：上游抓取失败（HTTP/网络）同样不得动推荐指针，也不得落包。</summary>
    [TestMethod]
    public async Task Failed_fetch_keeps_the_pinned_data_package()
    {
        byte[]? cty = CtyBytes;
        var failCty = false;

        await using var stub = StubHttpServer.Start(request =>
        {
            if (request.Path != CtyPath)
            {
                return StubResponse.Ok(ScpBytes);
            }

            return failCty || cty is null ? StubResponse.Status(503) : StubResponse.Ok(cty);
        });

        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await harness.EnrollAsync(
            await harness.CreateInviteAsync(admin.Token, DeviceRole.Member),
            "member-pc");

        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));
        var pinned = (await DataPackagesAsync(harness, admin.Token)).Single(item => item.Id == refreshed.PackageId);
        Assert.AreEqual(HttpStatusCode.OK, (await harness.PostJsonAsync(
            "/api/admin/pin", new PinRequest(PackageKind.Data, pinned.Id), admin.Token)).StatusCode);

        failCty = true;
        var failed = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.PostJsonAsync(RefreshPath, new DataRefreshRequest(new[] { "cty" }), admin.Token));
        Assert.AreEqual("failed", failed.Results.Single().Status);
        StringAssert.Contains(failed.Results.Single().Reason, "503");
        Assert.IsNull(failed.PackageId);

        var state = await ServerHarness.ReadAsync<CompositionState>(await harness.GetAsync("/api/state", member.Token));
        Assert.AreEqual(pinned.Id, state.Data!.PackageId, "AC5：抓取失败不得改动推荐指针");
        Assert.AreEqual(pinned.Version, state.Data.Version);
        CollectionAssert.AreEquivalent(
            new[]
            {
                new PackageFileInfo("wl_cty.dat", ServerHarness.Sha256Hex(CtyBytes)),
                new PackageFileInfo("MASTER.SCP", ServerHarness.Sha256Hex(ScpBytes)),
            },
            state.Data.Files.ToArray());
        Assert.AreEqual(1, (await DataPackagesAsync(harness, admin.Token)).Count);
    }

    /// <summary>
    /// 升级路径：T8 时期已经抓过两份（<c>data_sources</c> 有行），但当时**没有**经过 T11 的组装，
    /// 所以 <c>packages</c> 里没有 data 行。这样的库升级上来后，第一次「未变」刷新必须把包补齐。
    /// </summary>
    [TestMethod]
    public async Task Seeded_sources_without_a_package_get_assembled_on_the_first_unchanged_refresh()
    {
        await using var stub = StubHttpServer.Start(DefaultHandler());
        await using var harness = await StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();

        // 直接把 T8 形态的行塞进服务端自己用的那个仓储（同一进程、同一个库）
        var sources = harness.Services.GetRequiredService<DataSourcesRepository>();
        var seeded = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
        var ctySha = ServerHarness.Sha256Hex(CtyBytes);
        var scpSha = ServerHarness.Sha256Hex(ScpBytes);
        sources.Upsert(new DataSourceRecord("cty", stub.BaseUrl + CtyPath, "\"" + ctySha + "\"", ctySha,
            "20261023", CtyBytes.Length, "wl_cty.dat", seeded, seeded));
        sources.Upsert(new DataSourceRecord("scp", stub.BaseUrl + ScpPath, "\"" + scpSha + "\"", scpSha,
            "2026.10.30", ScpBytes.Length, "MASTER.SCP", seeded, seeded));
        Assert.AreEqual(0, (await DataPackagesAsync(harness, admin.Token)).Count, "前提：库里还没有 data 包");

        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, admin.Token)));

        CollectionAssert.AreEqual(new[] { "unchanged", "unchanged" }, refreshed.Results.Select(item => item.Status).ToArray());
        Assert.IsNotNull(refreshed.PackageId, "升级上来的库第一次刷新必须补齐数据包");
        Assert.AreEqual(1, (await DataPackagesAsync(harness, admin.Token)).Count);
    }

    // ---------------------------------------------------------------- helpers

    private const string RefreshPath = "/api/admin/data/refresh";

    /// <summary>读取现有的 `kind=data` 包列表（走管理员只读列表，不碰数据库内部）。</summary>
    private static async Task<List<PackageItem>> DataPackagesAsync(ServerHarness harness, string adminToken) =>
        await ServerHarness.ReadAsync<List<PackageItem>>(
            await harness.GetAsync("/api/admin/packages?kind=data", adminToken));

    /// <summary>stub 处理器：按路径分别回两份样例数据（路径不是已知的两条就 404）。</summary>
    private static Func<StubRequest, StubResponse> DefaultHandler() => request => request.Path switch
    {
        CtyPath => StubResponse.Ok(CtyBytes),
        ScpPath => StubResponse.Ok(ScpBytes),
        _ => StubResponse.Status(404),
    };

    /// <summary>
    /// 起一个服务端：数据源 URL 经**启动参数**进入 <see cref="ServerOptions"/>
    /// （不借 configure 改组合根的读取顺序），configure 只负责注入 stub 用的 HttpClient。
    /// </summary>
    private static Task<ServerHarness> StartWithStubAsync(StubHttpServer stub, string? adminInviteCode = null) =>
        ServerHarness.StartAsync(
            adminInviteCode,
            builder => builder.Services.AddSingleton(new HttpClient()),
            "--data-cty-url", stub.BaseUrl + CtyPath,
            "--data-scp-url", stub.BaseUrl + ScpPath);
}
