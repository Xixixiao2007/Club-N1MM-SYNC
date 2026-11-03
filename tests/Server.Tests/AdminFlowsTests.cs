using System.Net;
using System.Text;
using ClubN1MM.Server.Endpoints;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>
/// T7：管理员在客户端内能完成的七件事，逐条按 <c>tickets/T7-admin-flows.md</c> 的 AC 编号分组。
/// 全部走真 Kestrel + 真 HTTP（沿用 <see cref="ServerHarness"/>，未改动它）。
/// </summary>
[TestClass]
public sealed class AdminFlowsTests
{
    // ---------- AC1：上传程序包 / 数据包 / 配置包（三种 kind 都要） ----------

    [TestMethod]
    public async Task Upload_accepts_program_data_and_config_kinds()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var program = await UploadAsync(harness, admin.Token, "program", "1.0.11469", "program-bytes", "N1MMInstaller.exe");
        var data = await UploadAsync(harness, admin.Token, "data", "2026.10.30", "cty-and-scp", "data.zip");
        var config = await UploadAsync(harness, admin.Token, "config", "club-2026-11", "shared-ini", "club.ini");

        Assert.AreNotEqual(program.Id, data.Id);
        Assert.AreNotEqual(data.Id, config.Id);
        Assert.AreNotEqual(program.Id, config.Id);

        // 服务端把三种 kind 都真的存成了独立发布单元（列表是面板挑选发布对象的入口）
        var packages = await ServerHarness.ReadAsync<List<PackageItem>>(
            await harness.GetAsync("/api/admin/packages", admin.Token));

        Assert.AreEqual(3, packages.Count, "三个 kind 各一条，且不互相覆盖");
        CollectionAssert.AreEquivalent(
            new[] { PackageKind.Program, PackageKind.Data, PackageKind.Config },
            packages.Select(item => item.Kind).ToArray());

        // 面板按类型筛选（?kind=）也要能用
        var programOnly = await ServerHarness.ReadAsync<List<PackageItem>>(
            await harness.GetAsync("/api/admin/packages?kind=program", admin.Token));
        Assert.AreEqual(1, programOnly.Count);
        Assert.AreEqual(PackageKind.Program, programOnly[0].Kind);
        Assert.AreEqual(program.Id, programOnly[0].Id);

        // 配置包发布后出现在 /api/state 的 configs 里 —— 证明它不是"传得进去但用不上"的假 kind
        var publish = await harness.PostJsonAsync(
            $"/api/admin/packages/{config.Id}/state",
            new PackageStateRequest(PackageState.Published),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, publish.StatusCode);

        var state = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));
        Assert.AreEqual(1, state.Configs.Count);
        Assert.AreEqual("club-2026-11", state.Configs[0].Version);
    }

    // ---------- AC2：发布（draft → published）、撤回（→ archived） ----------

    [TestMethod]
    public async Task Publish_then_archive_changes_state_and_is_audited()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var uploaded = await UploadAsync(harness, admin.Token, "program", "1.0.11469", "publish-me");

        var published = await harness.PostJsonAsync(
            $"/api/admin/packages/{uploaded.Id}/state",
            new PackageStateRequest(PackageState.Published),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, published.StatusCode);
        Assert.AreEqual(PackageState.Published,
            (await ServerHarness.ReadAsync<PackageStateResponse>(published)).State);

        var archived = await harness.PostJsonAsync(
            $"/api/admin/packages/{uploaded.Id}/state",
            new PackageStateRequest(PackageState.Archived),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, archived.StatusCode);
        Assert.AreEqual(PackageState.Archived,
            (await ServerHarness.ReadAsync<PackageStateResponse>(archived)).State);

        // 撤回后再发布必须被拒（draft → published → archived 是单向的）
        var revive = await harness.PostJsonAsync(
            $"/api/admin/packages/{uploaded.Id}/state",
            new PackageStateRequest(PackageState.Published),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.Conflict, revive.StatusCode, "归档不可复活");

        var events = await ServerHarness.ReadAsync<List<AuditItem>>(
            await harness.GetAsync("/api/admin/audit?limit=100", admin.Token));
        var actions = events.Select(item => item.Action).ToList();
        CollectionAssert.Contains(actions, "package.publish");
        CollectionAssert.Contains(actions, "package.archive");
    }

    // ---------- AC3：切换推荐版（program 与 data 各一个指针） ----------

    [TestMethod]
    public async Task Pin_switches_program_and_data_pointers_independently()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var programOld = await PublishAsync(harness, admin.Token, "program", "1.0.10715", "old-program");
        var programNew = await PublishAsync(harness, admin.Token, "program", "1.0.11469", "new-program");
        var data = await PublishAsync(harness, admin.Token, "data", "2026.10.30", "data");

        Assert.AreEqual(HttpStatusCode.OK, (await PinAsync(harness, admin.Token, PackageKind.Program, programOld.Id)).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await PinAsync(harness, admin.Token, PackageKind.Data, data.Id)).StatusCode);

        var first = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));
        Assert.IsNotNull(first.Program);
        Assert.IsNotNull(first.Data);
        Assert.AreEqual("1.0.10715", first.Program!.Version);

        // 只动 program 指针 → program 换版，data 保持不动（两个指针互不影响）
        Assert.AreEqual(HttpStatusCode.OK, (await PinAsync(harness, admin.Token, PackageKind.Program, programNew.Id)).StatusCode);

        var second = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));
        Assert.IsNotNull(second.Program);
        Assert.IsNotNull(second.Data);
        Assert.AreEqual("1.0.11469", second.Program!.Version, "program 指针应切到新版");
        Assert.AreEqual(data.Id, second.Data!.PackageId, "data 指针不应被 program 的切换带动");
        Assert.AreEqual("2026.10.30", second.Data!.Version);
    }

    // ---------- AC4：设备列表 + 撤销单台（撤销后该机请求 401/403） ----------

    [TestMethod]
    public async Task Device_list_and_revoke_blocks_further_requests_with_401()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var memberCode = await harness.CreateInviteAsync(admin.Token, DeviceRole.Member, canUpload: false);
        var member = await harness.EnrollAsync(memberCode, "member-pc");

        // 撤销前：成员自己的 /api/state 正常（证明 401 是撤销造成的，不是本来就坏）
        Assert.AreEqual(HttpStatusCode.OK, (await harness.GetAsync("/api/state", member.Token)).StatusCode);

        var listed = await ServerHarness.ReadAsync<List<DeviceItem>>(
            await harness.GetAsync("/api/admin/devices", admin.Token));
        Assert.AreEqual(2, listed.Count);
        var memberRow = listed.Single(item => item.Id == member.DeviceId);
        Assert.AreEqual("member-pc", memberRow.Name);
        Assert.AreEqual(DeviceRole.Member, memberRow.Role);
        Assert.IsNull(memberRow.RevokedAt, "未撤销时 revoked_at 必须为 null");

        var revoke = await harness.Client.SendAsync(
            harness.NewRequest(HttpMethod.Delete, $"/api/admin/devices/{member.DeviceId}", admin.Token));
        Assert.AreEqual(HttpStatusCode.OK, revoke.StatusCode);
        var revoked = await ServerHarness.ReadAsync<DeviceRevokeResponse>(revoke);
        Assert.AreEqual(member.DeviceId, revoked.DeviceId);
        Assert.IsFalse(revoked.AlreadyRevoked);
        Assert.IsNotNull(revoked.RevokedAt);

        // 撤销后：该机的令牌在任何需要认证的端点都视为无效 → 401（不是 403：令牌已不属于有效设备，D11）
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await harness.GetAsync("/api/state", member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await harness.GetAsync("/api/admin/devices", member.Token)).StatusCode);

        // 列表里能看到撤销时间
        var afterList = await ServerHarness.ReadAsync<List<DeviceItem>>(
            await harness.GetAsync("/api/admin/devices", admin.Token));
        Assert.IsNotNull(afterList.Single(item => item.Id == member.DeviceId).RevokedAt);

        // 管理员自己仍可用（撤销只对目标设备生效）
        Assert.AreEqual(HttpStatusCode.OK, (await harness.GetAsync("/api/state", admin.Token)).StatusCode);

        // 撤设备必须落审计
        var events = await ServerHarness.ReadAsync<List<AuditItem>>(
            await harness.GetAsync("/api/admin/audit?limit=100", admin.Token));
        var revokeEvent = events.Single(item => item.Action == "device.revoke");
        Assert.AreEqual(admin.DeviceId, revokeEvent.DeviceId, "审计要记到操作者，不是被撤销者");
        Assert.IsTrue(revokeEvent.Payload.Contains(member.DeviceId.ToString("D"), StringComparison.OrdinalIgnoreCase),
            "审计 payload 要能指认被撤销的是哪台设备");

        // 幂等：再撤一次仍 200，但标记 already_revoked
        var again = await harness.Client.SendAsync(
            harness.NewRequest(HttpMethod.Delete, $"/api/admin/devices/{member.DeviceId}", admin.Token));
        Assert.AreEqual(HttpStatusCode.OK, again.StatusCode);
        Assert.IsTrue((await ServerHarness.ReadAsync<DeviceRevokeResponse>(again)).AlreadyRevoked);

        // 未知设备 → 404（不是 500、不是静默成功）
        var missing = await harness.Client.SendAsync(
            harness.NewRequest(HttpMethod.Delete, $"/api/admin/devices/{Guid.NewGuid()}", admin.Token));
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
    }

    // ---------- AC5：生成邀请码（可指定 role 与 can_upload） ----------

    [TestMethod]
    public async Task Invite_carries_role_and_can_upload_to_the_enrolled_device()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var uploaderCode = await harness.CreateInviteAsync(admin.Token, DeviceRole.Member, canUpload: true);
        var uploader = await harness.EnrollAsync(uploaderCode, "upload-capable-member");
        Assert.AreEqual(DeviceRole.Member, uploader.Role, "role 按邀请码指定");
        Assert.IsTrue(uploader.CanUpload, "can_upload 按邀请码指定");

        // can_upload 不是"客户端自述"：该设备真的能上传（D2/D3）
        var uploaded = await UploadAsync(harness, uploader.Token, "program", "1.0.0", "member-upload");
        Assert.AreNotEqual(Guid.Empty, uploaded.Id);

        var secondAdminCode = await harness.CreateInviteAsync(admin.Token, DeviceRole.Admin, canUpload: true);
        var secondAdmin = await harness.EnrollAsync(secondAdminCode, "admin-pc-2");
        Assert.AreEqual(DeviceRole.Admin, secondAdmin.Role);
        Assert.AreEqual(HttpStatusCode.OK, (await harness.GetAsync("/api/admin/devices", secondAdmin.Token)).StatusCode);

        var events = await ServerHarness.ReadAsync<List<AuditItem>>(
            await harness.GetAsync("/api/admin/audit?limit=100", admin.Token));
        Assert.AreEqual(2, events.Count(item => item.Action == "invite.create"),
            "每张邀请码都要落一条审计");
    }

    // ---------- AC6：设置冻结窗口与周末开关 ----------

    [TestMethod]
    public async Task Freeze_windows_and_weekend_switch_can_be_set_and_read_back()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        // 默认值：周末冻结默认**开**（human 2026-11-03 定 D13，T6 实施；原断言写「默认关」是当年未决时的占位）
        var initial = await ServerHarness.ReadAsync<SettingsResponse>(
            await harness.GetAsync("/api/admin/settings", admin.Token));
        Assert.IsTrue(initial.WeekendFreezeEnabled);

        var toggled = await harness.PostJsonAsync(
            "/api/admin/settings",
            new SettingsRequest(UploadsEnabled: null, WeekendFreezeEnabled: true),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, toggled.StatusCode);
        Assert.IsTrue((await ServerHarness.ReadAsync<SettingsResponse>(toggled)).WeekendFreezeEnabled);

        var readBack = await ServerHarness.ReadAsync<SettingsResponse>(
            await harness.GetAsync("/api/admin/settings", admin.Token));
        Assert.IsTrue(readBack.WeekendFreezeEnabled, "周末开关必须能被读回（面板要显示当前值）");

        // 冻结窗口：设一个比赛周末（D13 的 UTC 周五 10:00 → 周一 12:00 形态）
        var window = new FreezeWindowItem(
            new DateTimeOffset(2026, 11, 6, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.Zero));

        var setFreeze = await harness.PostJsonAsync(
            "/api/admin/freeze",
            new FreezeWindowsRequest(new[] { window }),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, setFreeze.StatusCode);

        var freeze = await ServerHarness.ReadAsync<FreezeWindowsResponse>(
            await harness.GetAsync("/api/admin/freeze", admin.Token));
        Assert.AreEqual(1, freeze.Windows.Count);
        Assert.AreEqual(window.StartUtc, freeze.Windows[0].StartUtc);
        Assert.AreEqual(window.EndUtc, freeze.Windows[0].EndUtc);

        // 非法窗口（结束早于开始）必须拒绝，而不是存进去
        var invalid = await harness.PostJsonAsync(
            "/api/admin/freeze",
            new FreezeWindowsRequest(new[]
            {
                new FreezeWindowItem(window.EndUtc, window.StartUtc),
            }),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);

        // 整体替换：再发一次空集合即清空
        var clear = await harness.PostJsonAsync(
            "/api/admin/freeze",
            new FreezeWindowsRequest(Array.Empty<FreezeWindowItem>()),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, clear.StatusCode);
        Assert.AreEqual(0, (await ServerHarness.ReadAsync<FreezeWindowsResponse>(
            await harness.GetAsync("/api/admin/freeze", admin.Token))).Windows.Count);

        // 设窗口也要落审计（每步服务端落审计）
        var events = await ServerHarness.ReadAsync<List<AuditItem>>(
            await harness.GetAsync("/api/admin/audit?limit=100", admin.Token));
        CollectionAssert.Contains(events.Select(item => item.Action).ToList(), "settings.freeze");
        CollectionAssert.Contains(events.Select(item => item.Action).ToList(), "settings.update");
    }

    // ---------- AC7：非管理员 → 每个 admin 端点都 403 ----------

    [TestMethod]
    public async Task Every_admin_endpoint_returns_403_for_a_member_device()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var memberCode = await harness.CreateInviteAsync(admin.Token, DeviceRole.Member, canUpload: false);
        var member = await harness.EnrollAsync(memberCode, "plain-member");

        // 成员自己的端点仍然通（403 是权限判定，不是整个服务不可用）
        Assert.AreEqual(HttpStatusCode.OK, (await harness.GetAsync("/api/state", member.Token)).StatusCode);

        var anyId = Guid.NewGuid();

        // 读类
        Assert.AreEqual(HttpStatusCode.Forbidden, (await harness.GetAsync("/api/admin/devices", member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await harness.GetAsync("/api/admin/packages", member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await harness.GetAsync("/api/admin/settings", member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await harness.GetAsync("/api/admin/freeze", member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await harness.GetAsync("/api/admin/audit", member.Token)).StatusCode);

        // 写类（请求体合法，确保拒绝发生在权限判定而不是参数绑定）
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await harness.PostJsonAsync("/api/admin/settings", new SettingsRequest(true, true), member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await harness.PostJsonAsync("/api/admin/freeze", new FreezeWindowsRequest(Array.Empty<FreezeWindowItem>()), member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await harness.PostJsonAsync("/api/admin/invites", new InviteRequest(DeviceRole.Admin, true, 60), member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await harness.PostJsonAsync("/api/admin/pin", new PinRequest(PackageKind.Program, anyId), member.Token)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await harness.PostJsonAsync($"/api/admin/packages/{anyId}/state", new PackageStateRequest(PackageState.Published), member.Token)).StatusCode);

        // 撤设备
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Delete, $"/api/admin/devices/{anyId}", member.Token))).StatusCode);

        // 反向对照：同一批请求用管理员令牌不是 403（否则上面的 403 可能只是路由不存在）
        Assert.AreEqual(HttpStatusCode.OK, (await harness.GetAsync("/api/admin/devices", admin.Token)).StatusCode);
    }

    [TestMethod]
    public async Task Admin_endpoints_without_token_return_401()
    {
        await using var harness = await ServerHarness.StartAsync();

        Assert.AreEqual(HttpStatusCode.Unauthorized, (await harness.GetAsync("/api/admin/devices", null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await harness.GetAsync("/api/admin/freeze", null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await harness.GetAsync("/api/admin/packages", null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await harness.GetAsync("/api/admin/settings", null)).StatusCode);
    }

    // ---------- 小工具 ----------

    private static async Task<UploadResponse> UploadAsync(
        ServerHarness harness,
        string token,
        string kind,
        string version,
        string content,
        string filename = "N1MMInstaller.exe")
    {
        var response = await harness.UploadPackageAsync(token, kind, version, Encoding.UTF8.GetBytes(content), filename);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, $"{kind} 包应当上传成功");
        return await ServerHarness.ReadAsync<UploadResponse>(response);
    }

    private static async Task<UploadResponse> PublishAsync(
        ServerHarness harness,
        string token,
        string kind,
        string version,
        string content)
    {
        var uploaded = await UploadAsync(harness, token, kind, version, content);
        var publish = await harness.PostJsonAsync(
            $"/api/admin/packages/{uploaded.Id}/state",
            new PackageStateRequest(PackageState.Published),
            token);
        Assert.AreEqual(HttpStatusCode.OK, publish.StatusCode);
        return uploaded;
    }

    private static Task<HttpResponseMessage> PinAsync(
        ServerHarness harness,
        string token,
        PackageKind kind,
        Guid packageId) =>
        harness.PostJsonAsync("/api/admin/pin", new PinRequest(kind, packageId), token);
}
