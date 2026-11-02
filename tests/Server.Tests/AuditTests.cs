using System.Net;
using System.Text;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>AC9：上传 / 发布 / 钉版本 都要落一条 AuditEvent。</summary>
[TestClass]
public sealed class AuditTests
{
    [TestMethod]
    public async Task Upload_publish_and_pin_each_write_an_audit_event()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var content = Encoding.UTF8.GetBytes("audited installer");

        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.10715", content));

        var publishResponse = await harness.PostJsonAsync(
            $"/api/admin/packages/{uploaded.Id}/state",
            new PackageStateRequest(PackageState.Published),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, publishResponse.StatusCode);

        var pinResponse = await harness.PostJsonAsync(
            "/api/admin/pin",
            new PinRequest(PackageKind.Program, uploaded.Id),
            admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, pinResponse.StatusCode);

        var auditResponse = await harness.GetAsync("/api/admin/audit?limit=100", admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, auditResponse.StatusCode);

        var events = await ServerHarness.ReadAsync<List<AuditItem>>(auditResponse);
        var actions = events.Select(item => item.Action).ToList();

        CollectionAssert.Contains(actions, "package.upload", "AC9：上传必须落审计");
        CollectionAssert.Contains(actions, "package.publish", "AC9：发布必须落审计");
        CollectionAssert.Contains(actions, "package.pin", "AC9：钉版本必须落审计");

        Assert.IsTrue(
            events.All(item => item.DeviceId == admin.DeviceId),
            "审计必须记到具体设备上");
    }

    [TestMethod]
    public async Task Duplicate_upload_is_audited_with_duplicate_flag()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var content = Encoding.UTF8.GetBytes("same bytes twice");

        await harness.UploadPackageAsync(admin.Token, "program", "1.0.0", content);
        await harness.UploadPackageAsync(admin.Token, "program", "1.0.0", content);

        var events = await ServerHarness.ReadAsync<List<AuditItem>>(
            await harness.GetAsync("/api/admin/audit?limit=100", admin.Token));

        var uploads = events.Where(item => item.Action == "package.upload").ToList();
        Assert.AreEqual(2, uploads.Count, "每次上传都要有一条审计（含重复上传）");
        Assert.IsTrue(uploads.Any(upload => upload.Payload.Contains("\"duplicate\":true", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Audit_requires_admin()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var memberCode = await harness.CreateInviteAsync(admin.Token, DeviceRole.Member, canUpload: false);
        var member = await harness.EnrollAsync(memberCode, "member-pc");

        var response = await harness.GetAsync("/api/admin/audit", member.Token);

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
