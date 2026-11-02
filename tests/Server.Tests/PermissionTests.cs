using System.Net;
using System.Text;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>
/// AC6 / AC7：上传权限由**服务端**判定（D3）。
/// 成员默认不能传；关掉全局上传通道后，即使被授予 can_upload 的成员也不能传，而管理员不受影响。
/// </summary>
[TestClass]
public sealed class PermissionTests
{
    [TestMethod]
    public async Task Member_without_upload_permission_gets_403()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var memberCode = await harness.CreateInviteAsync(admin.Token, DeviceRole.Member, canUpload: false);
        var member = await harness.EnrollAsync(memberCode, "member-pc");

        Assert.AreEqual(DeviceRole.Member, member.Role);
        Assert.IsFalse(member.CanUpload);

        var response = await harness.UploadPackageAsync(
            member.Token, "program", "9.9.9", Encoding.UTF8.GetBytes("member attempt"));

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode, "AC6：成员设备上传必须 403");
    }

    [TestMethod]
    public async Task Disabling_uploads_blocks_member_but_not_admin()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        // 被授予 can_upload 的成员：通道开着时能传（证明 403 不是因为 can_upload 恰好为 false）
        var memberCode = await harness.CreateInviteAsync(admin.Token, DeviceRole.Member, canUpload: true);
        var member = await harness.EnrollAsync(memberCode, "trusted-member-pc");
        Assert.IsTrue(member.CanUpload);

        var allowed = await harness.UploadPackageAsync(
            member.Token, "data", "1.0.0", Encoding.UTF8.GetBytes("cty.dat v1"));
        Assert.AreEqual(HttpStatusCode.OK, allowed.StatusCode, "通道开着时被授权成员应当能上传");

        // 关掉全局上传通道
        var settingsResponse = await harness.PostJsonAsync(
            "/api/admin/settings",
            new SettingsRequest(UploadsEnabled: false, WeekendFreezeEnabled: null),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, settingsResponse.StatusCode);

        var blocked = await harness.UploadPackageAsync(
            member.Token, "data", "1.0.1", Encoding.UTF8.GetBytes("cty.dat v2"));
        Assert.AreEqual(HttpStatusCode.Forbidden, blocked.StatusCode, "AC7：通道关闭后成员上传必须 403");

        var adminUpload = await harness.UploadPackageAsync(
            admin.Token, "program", "1.0.10715", Encoding.UTF8.GetBytes("admin installer"));
        Assert.AreEqual(HttpStatusCode.OK, adminUpload.StatusCode, "AC7：通道关闭不影响管理员上传");
    }

    [TestMethod]
    public async Task State_reports_uploads_disabled_after_admin_turns_it_off()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var before = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));
        Assert.IsTrue(before.UploadsEnabled, "D2：上传通道默认是开的");

        await harness.PostJsonAsync(
            "/api/admin/settings",
            new SettingsRequest(UploadsEnabled: false, WeekendFreezeEnabled: null),
            admin.Token);

        var after = await ServerHarness.ReadAsync<CompositionState>(
            await harness.GetAsync("/api/state", admin.Token));
        Assert.IsFalse(after.UploadsEnabled);
    }
}
