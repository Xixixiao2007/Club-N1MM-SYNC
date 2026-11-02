using System.Net;
using System.Text;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>AC5：钉住推荐版后，<c>/api/state</c> 的 <c>program.version</c> 等于上传时的 version。</summary>
[TestClass]
public sealed class PinTests
{
    [TestMethod]
    public async Task Pin_makes_program_version_visible_in_state()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var content = Encoding.UTF8.GetBytes("program package for pinning");

        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.10715", content));

        var pinResponse = await harness.PostJsonAsync(
            "/api/admin/pin",
            new PinRequest(PackageKind.Program, uploaded.Id),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, pinResponse.StatusCode);

        var stateResponse = await harness.GetAsync("/api/state", admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, stateResponse.StatusCode);

        var state = await ServerHarness.ReadAsync<CompositionState>(stateResponse);
        Assert.IsNotNull(state.Program, "AC5：钉住后 state.program 不能为 null");
        Assert.AreEqual("1.0.10715", state.Program!.Version);
        Assert.AreEqual(uploaded.Sha256, state.Program.Sha256);
        Assert.AreEqual(content.Length, state.Program.Size);
    }

    [TestMethod]
    public async Task Pin_config_package_is_rejected()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "config", "2026.11-a", Encoding.UTF8.GetBytes("ini")));

        var response = await harness.PostJsonAsync(
            "/api/admin/pin",
            new PinRequest(PackageKind.Config, uploaded.Id),
            admin.Token);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, "D6：配置包没有单一推荐指针");
    }

    [TestMethod]
    public async Task Pin_requires_admin()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.0", Encoding.UTF8.GetBytes("x")));

        var memberCode = await harness.CreateInviteAsync(admin.Token, DeviceRole.Member, canUpload: false);
        var member = await harness.EnrollAsync(memberCode, "member-pc");

        var response = await harness.PostJsonAsync(
            "/api/admin/pin",
            new PinRequest(PackageKind.Program, uploaded.Id),
            member.Token);

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
