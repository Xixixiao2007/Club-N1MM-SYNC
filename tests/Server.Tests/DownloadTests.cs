using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>AC8：下载回来的字节 sha256 与元数据一致。</summary>
[TestClass]
public sealed class DownloadTests
{
    [TestMethod]
    public async Task Download_bytes_match_metadata_sha256()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var content = Encoding.UTF8.GetBytes("payload whose bytes must round-trip exactly");

        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.10715", content));

        var download = await harness.GetAsync($"/api/packages/{uploaded.Id}/download", admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, download.StatusCode);

        var bytes = await download.Content.ReadAsByteArrayAsync();
        Assert.AreEqual(uploaded.Sha256, ServerHarness.Sha256Hex(bytes), "AC8：下载字节的 sha256 必须等于元数据");
        CollectionAssert.AreEqual(content, bytes, "字节必须逐字节一致");
    }

    [TestMethod]
    public async Task Download_requires_device_token()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.0", Encoding.UTF8.GetBytes("x")));

        var response = await harness.GetAsync($"/api/packages/{uploaded.Id}/download", token: null);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task Download_unknown_package_returns_404()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var response = await harness.GetAsync($"/api/packages/{Guid.NewGuid()}/download", admin.Token);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>SPEC §4：下载支持 Range（断点续传的地基）。</summary>
    [TestMethod]
    public async Task Download_supports_range_requests()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var content = Encoding.UTF8.GetBytes("0123456789");

        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.0", content));

        var request = harness.NewRequest(HttpMethod.Get, $"/api/packages/{uploaded.Id}/download", admin.Token);
        request.Headers.Range = new RangeHeaderValue(2, 5);

        var response = await harness.Client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.PartialContent, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes("2345"), bytes);
    }
}
