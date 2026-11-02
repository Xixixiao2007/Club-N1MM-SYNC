using System.Net;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>AC2：用首次启动打印的管理员邀请码 <c>POST /api/enroll</c> 拿到 admin 设备。</summary>
[TestClass]
public sealed class EnrollTests
{
    [TestMethod]
    public async Task Enroll_with_admin_invite_returns_device_token_and_admin_role()
    {
        await using var harness = await ServerHarness.StartAsync();
        var inviteCode = harness.AdminInviteCode;

        var response = await harness.PostJsonAsync(
            "/api/enroll",
            new EnrollRequest(inviteCode, "admin-pc"),
            token: null);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var enrolled = await ServerHarness.ReadAsync<EnrollResponse>(response);
        Assert.AreNotEqual(Guid.Empty, enrolled.DeviceId);
        Assert.IsFalse(string.IsNullOrWhiteSpace(enrolled.Token), "必须返回设备令牌");
        Assert.AreEqual(DeviceRole.Admin, enrolled.Role, "AC2：管理员邀请码换来的必须是 admin 角色");
        Assert.IsTrue(enrolled.CanUpload);
    }

    [TestMethod]
    public async Task Enroll_twice_with_same_invite_returns_conflict()
    {
        await using var harness = await ServerHarness.StartAsync();
        var inviteCode = harness.AdminInviteCode;

        var first = await harness.PostJsonAsync(
            "/api/enroll", new EnrollRequest(inviteCode, "admin-pc"), token: null);
        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);

        var second = await harness.PostJsonAsync(
            "/api/enroll", new EnrollRequest(inviteCode, "impostor-pc"), token: null);
        Assert.AreEqual(HttpStatusCode.Conflict, second.StatusCode, "邀请码是一次性的（SPEC §4 幂等）");
    }
}
