using System.Net;
using System.Text;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>AC4：上传返回 id 与 sha256；同内容再传一次返回**同一个** id（幂等）。</summary>
[TestClass]
public sealed class UploadTests
{
    [TestMethod]
    public async Task Upload_returns_id_and_sha256_matching_content()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var content = Encoding.UTF8.GetBytes("N1MM installer bytes v1");

        var response = await harness.UploadPackageAsync(admin.Token, "program", "1.0.10715", content);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(response);
        Assert.AreNotEqual(Guid.Empty, uploaded.Id);
        Assert.AreEqual(ServerHarness.Sha256Hex(content), uploaded.Sha256);
    }

    [TestMethod]
    public async Task Upload_same_content_twice_returns_same_id()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var content = Encoding.UTF8.GetBytes("identical installer bytes");

        var first = await harness.UploadPackageAsync(admin.Token, "program", "1.0.10715", content);
        var second = await harness.UploadPackageAsync(admin.Token, "program", "1.0.10715", content);

        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode);

        var firstBody = await ServerHarness.ReadAsync<UploadResponse>(first);
        var secondBody = await ServerHarness.ReadAsync<UploadResponse>(second);

        Assert.AreEqual(firstBody.Id, secondBody.Id, "AC4：同 sha256 必须幂等返回同一个 id");
        Assert.AreEqual(firstBody.Sha256, secondBody.Sha256);
    }

    [TestMethod]
    public async Task Upload_different_content_gets_different_id()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var first = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.0", Encoding.UTF8.GetBytes("bytes-A")));
        var second = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.1", Encoding.UTF8.GetBytes("bytes-B")));

        Assert.AreNotEqual(first.Id, second.Id);
    }
}
