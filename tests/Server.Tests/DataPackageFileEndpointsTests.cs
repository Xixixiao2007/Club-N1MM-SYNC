using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClubN1MM.Server.Endpoints;
using ClubN1MM.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>
/// C1 判定用例的共享底座：**零外网**的两成员数据包样例 + 刷新 / pin / 清单读取。
///
/// <para>刻意不用 <c>PackageFileInfo</c> 之类的新 DTO 反序列化，而是直接读 JSON：
/// ① 这样"红阶段"（端点还不存在时）本文件也能编译，失败是**行为**失败而不是编译失败；
/// ② 它钉的是线上契约（snake_case 字段、对象数组），不是某个 C# 类型的形状。</para>
/// </summary>
internal static class DataPackageEndpointTestKit
{
    public const string CtyPath = "/cty/wl_cty.dat";

    public const string ScpPath = "/scp/MASTER.SCP";

    public const string RefreshPath = "/api/admin/data/refresh";

    /// <summary>样例内容取自 R1 实测的文件形状（只作样例常量，不联网）。</summary>
    public static readonly byte[] CtyBytes = Encoding.UTF8.GetBytes("""
        # WL_CTY.DAT sample (shape taken from R1 measurement)
        =VER20261023
        Albania:            14:  28:  NA:   42.00:  -20.00:  -1.0:  ZA
        """);

    public static readonly byte[] ScpBytes = Encoding.UTF8.GetBytes("""
        !!Order,1,1
        #
        # Super Check Partial
        # Release 2026.10.30
        #
        """);

    public static string FilesPath(Guid packageId) => $"/api/packages/{packageId}/files";

    public static string MemberPath(Guid packageId, string sha256) => $"/api/packages/{packageId}/files/{sha256}";

    public static string DownloadPath(Guid packageId) => $"/api/packages/{packageId}/download";

    /// <summary>stub 处理器：按路径分别回两份样例数据（路径不是已知的两条就 404）。</summary>
    public static Func<StubRequest, StubResponse> Handler() => request => request.Path switch
    {
        CtyPath => StubResponse.Ok(CtyBytes),
        ScpPath => StubResponse.Ok(ScpBytes),
        _ => StubResponse.Status(404),
    };

    /// <summary>
    /// 起一个服务端并把数据源 URL 经**启动参数**送进 <see cref="ServerOptions"/>；
    /// configure 只负责注入 stub 用的 HttpClient（与 DataWiringTests 的既有形态一致）。
    /// </summary>
    public static Task<ServerHarness> StartWithStubAsync(StubHttpServer stub) =>
        ServerHarness.StartAsync(
            null,
            builder => builder.Services.AddSingleton(new HttpClient()),
            "--data-cty-url", stub.BaseUrl + CtyPath,
            "--data-scp-url", stub.BaseUrl + ScpPath);

    /// <summary>触发一次管理员刷新，返回新落下的 <c>kind=data</c> 包 id（两份都成功是前提）。</summary>
    public static async Task<Guid> CreateDataPackageAsync(ServerHarness harness, string adminToken)
    {
        var refreshed = await ServerHarness.ReadAsync<DataRefreshResponse>(
            await harness.Client.SendAsync(harness.NewRequest(HttpMethod.Post, RefreshPath, adminToken)));

        Assert.AreEqual(2, refreshed.Results.Count, "前提：刷新应当检查两份数据源");
        Assert.IsNotNull(refreshed.PackageId, "前提：两份都入库后必须落一条 kind=data 包");
        return refreshed.PackageId!.Value;
    }

    /// <summary>把数据包钉为推荐版（AC4/AC5/AC6 的"已发布"前提）。</summary>
    public static async Task PinDataAsync(ServerHarness harness, string adminToken, Guid packageId)
    {
        var pin = await harness.PostJsonAsync(
            "/api/admin/pin",
            new PinRequest(PackageKind.Data, packageId),
            adminToken);
        Assert.AreEqual(HttpStatusCode.OK, pin.StatusCode, "前提：数据包必须能被 pin");
    }

    /// <summary>加入一个成员设备（下载端点的访问者）。</summary>
    public static async Task<EnrollResponse> EnrollMemberAsync(ServerHarness harness, EnrollResponse admin) =>
        await harness.EnrollAsync(
            await harness.CreateInviteAsync(admin.Token, DeviceRole.Member),
            "member-pc");

    /// <summary>
    /// 断言清单里的一个元素是 `{filename, sha256}` 对象。
    /// 若元素还是字符串（AC4 之前的空格拼接格式），第一句就红。
    /// </summary>
    public static void AssertFileEntry(JsonElement entry, string expectedFilename, string expectedSha256, string because)
    {
        Assert.AreEqual(JsonValueKind.Object, entry.ValueKind, $"{because}：files[] 每一项必须是对象，不是字符串");
        Assert.AreEqual(expectedFilename, entry.GetProperty("filename").GetString(), $"{because}：filename");
        Assert.AreEqual(expectedSha256, entry.GetProperty("sha256").GetString(), $"{because}：sha256");
    }
}

// ---------------------------------------------------------------- AC1：清单端点

/// <summary>AC1：<c>GET /api/packages/{id}/files</c> 的清单契约。</summary>
[TestClass]
public sealed class AC1_DataPackageManifestTests
{
    [TestMethod]
    public async Task AC1_list_files_returns_members_in_filename_order()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);

        var response = await harness.GetAsync(DataPackageEndpointTestKit.FilesPath(packageId), member.Token);
        var body = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, $"AC1：清单端点必须 200，实际正文：{body}");

        using var json = JsonDocument.Parse(body);
        var entries = json.RootElement.EnumerateArray().ToArray();
        Assert.AreEqual(2, entries.Length, "AC1：两成员数据包必须回报两项");

        // 顺序 = PackageRepository.ListFiles 的 ORDER BY filename（SQLite BINARY 排序 → 大写 M 在 w 之前）
        DataPackageEndpointTestKit.AssertFileEntry(
            entries[0], "MASTER.SCP", ServerHarness.Sha256Hex(DataPackageEndpointTestKit.ScpBytes), "AC1");
        DataPackageEndpointTestKit.AssertFileEntry(
            entries[1], "wl_cty.dat", ServerHarness.Sha256Hex(DataPackageEndpointTestKit.CtyBytes), "AC1");
    }

    [TestMethod]
    public async Task AC1_list_files_unknown_package_is_404()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var response = await harness.GetAsync($"/api/packages/{Guid.NewGuid()}/files", admin.Token);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, "AC1：包不存在必须 404（不是 500、也不是空数组）");
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.AreEqual(JsonValueKind.Object, json.RootElement.ValueKind, "AC1：错误响应必须是 JSON 对象");
        Assert.IsFalse(
            string.IsNullOrWhiteSpace(json.RootElement.GetProperty("error").GetString()),
            "AC1：错误响应必须带 error");
    }

    [TestMethod]
    public async Task AC1_list_files_for_a_non_data_package_is_its_manifest_not_an_error()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);

        // 单文件包（program）在 package_files 里没有行 → 清单是空数组，不是错误
        var uploaded = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(
                admin.Token, "program", "1.0.10715", Encoding.UTF8.GetBytes("program payload")));

        var response = await harness.GetAsync(DataPackageEndpointTestKit.FilesPath(uploaded.Id), member.Token);
        var body = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, $"AC1：非数据包必须 200，实际正文：{body}");

        using var json = JsonDocument.Parse(body);
        Assert.AreEqual(JsonValueKind.Array, json.RootElement.ValueKind, "AC1：清单必须是 JSON 数组");
        Assert.AreEqual(0, json.RootElement.GetArrayLength(), "AC1：非数据包的清单是空数组（不 500）");
    }
}

// ---------------------------------------------------------------- AC2：成员字节端点

/// <summary>AC2：<c>GET /api/packages/{id}/files/{sha256}</c> 的成员校验与字节语义。</summary>
[TestClass]
public sealed class AC2_DataPackageMemberDownloadTests
{
    [TestMethod]
    public async Task AC2_member_download_returns_the_manifest_bytes_and_filename()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);
        var ctySha = ServerHarness.Sha256Hex(DataPackageEndpointTestKit.CtyBytes);

        var response = await harness.GetAsync(DataPackageEndpointTestKit.MemberPath(packageId, ctySha), member.Token);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, "AC2：成员必须 200");

        var bytes = await response.Content.ReadAsByteArrayAsync();
        CollectionAssert.AreEqual(DataPackageEndpointTestKit.CtyBytes, bytes, "AC2：字节必须与 blobs/<sha256> 逐字节一致");
        Assert.AreEqual(ctySha, ServerHarness.Sha256Hex(bytes), "AC2：下载字节的 sha256 必须等于清单里的 sha256");

        var disposition = response.Content.Headers.ContentDisposition;
        Assert.IsNotNull(disposition, "AC2：必须带 Content-Disposition");
        StringAssert.Contains(disposition!.ToString(), "wl_cty.dat", "AC2：Content-Disposition 里必须出现成员文件名");
    }

    [TestMethod]
    public async Task AC2_sha256_outside_the_package_is_404()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);

        // 先在 blobs/ 里放一个"形状合法、字节真实存在"的 blob，但它不是这个数据包的成员：
        // 若端点不校验成员关系，这条就会 200 —— 那等于把 blobs 暴露成"知道 sha 就能读"。
        var outsider = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(
                admin.Token, "program", "9.9.9", Encoding.UTF8.GetBytes("not a member of the data package")));

        var response = await harness.GetAsync(
            DataPackageEndpointTestKit.MemberPath(packageId, outsider.Sha256), member.Token);
        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, "AC2：非成员必须 404（不能读任意 blob）");

        var unknownPackage = await harness.GetAsync(
            DataPackageEndpointTestKit.MemberPath(Guid.NewGuid(), outsider.Sha256), member.Token);
        Assert.AreEqual(HttpStatusCode.NotFound, unknownPackage.StatusCode, "AC2：未知包 id 必须 404");
    }

    [TestMethod]
    public async Task AC2_uppercase_sha256_is_404_so_the_manifest_form_is_the_only_form()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);
        var ctySha = ServerHarness.Sha256Hex(DataPackageEndpointTestKit.CtyBytes);
        var upper = ctySha.ToUpperInvariant();
        Assert.AreNotEqual(ctySha, upper, "前提：样例 sha 里必须含字母，否则大小写用例没有意义");

        var response = await harness.GetAsync(DataPackageEndpointTestKit.MemberPath(packageId, upper), member.Token);
        Assert.AreEqual(
            HttpStatusCode.NotFound,
            response.StatusCode,
            "AC2：大写形式不得命中 —— 清单只发一种规范形式，宽容会让同一个 blob 有两个 URL");

        // 反向证明 404 是因为大小写，而不是端点本身坏了
        var canonical = await harness.GetAsync(DataPackageEndpointTestKit.MemberPath(packageId, ctySha), member.Token);
        Assert.AreEqual(HttpStatusCode.OK, canonical.StatusCode, "AC2：规范形式（小写 hex）必须 200");
    }

    [TestMethod]
    public async Task AC2_non_sha256_segment_is_404_before_any_lookup()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);

        var onExisting = await harness.GetAsync(
            DataPackageEndpointTestKit.MemberPath(packageId, "not-a-sha"), member.Token);
        Assert.AreEqual(HttpStatusCode.NotFound, onExisting.StatusCode, "AC2：非 sha 段必须 404");
        StringAssert.Contains(
            await onExisting.Content.ReadAsStringAsync(),
            "64 位小写十六进制",
            "AC2：非 sha 段按形状拒绝（不是当查询键）");

        // 关键判据：形状校验必须先于包查找。若先查包，这里会是「包不存在」而不是形状错误。
        var onMissing = await harness.GetAsync(
            DataPackageEndpointTestKit.MemberPath(Guid.NewGuid(), "not-a-sha"), member.Token);
        Assert.AreEqual(HttpStatusCode.NotFound, onMissing.StatusCode, "AC2：未知包 + 非 sha 段同样 404");
        var missingBody = await onMissing.Content.ReadAsStringAsync();
        StringAssert.Contains(missingBody, "64 位小写十六进制", "AC2：形状校验在包查找之前");
        Assert.IsFalse(
            missingBody.Contains("包不存在", StringComparison.Ordinal),
            "AC2：垃圾段不得被当成包查找的触发者");
    }

    [TestMethod]
    public async Task AC2_member_whose_blob_is_missing_is_500()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);
        var ctySha = ServerHarness.Sha256Hex(DataPackageEndpointTestKit.CtyBytes);

        var blobPath = Path.Combine(harness.DataDir, "blobs", ctySha);
        Assert.IsTrue(File.Exists(blobPath), "前提：刷新后该成员的字节应当已落盘");
        File.Delete(blobPath);

        var response = await harness.GetAsync(DataPackageEndpointTestKit.MemberPath(packageId, ctySha), member.Token);
        Assert.AreEqual(
            HttpStatusCode.InternalServerError,
            response.StatusCode,
            "AC2：清单成员在、字节不在 → 500（真的不一致要响亮）");
        StringAssert.Contains(
            await response.Content.ReadAsStringAsync(),
            ctySha,
            "AC2：500 要指出是哪个成员的字节缺失");
    }

    [TestMethod]
    public async Task AC2_member_download_supports_range_requests()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);
        var ctySha = ServerHarness.Sha256Hex(DataPackageEndpointTestKit.CtyBytes);

        var request = harness.NewRequest(
            HttpMethod.Get, DataPackageEndpointTestKit.MemberPath(packageId, ctySha), member.Token);
        request.Headers.Range = new RangeHeaderValue(2, 5);

        var response = await harness.Client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.PartialContent, response.StatusCode, "AC2：成员下载必须支持 Range（206）");

        var bytes = await response.Content.ReadAsByteArrayAsync();
        CollectionAssert.AreEqual(
            DataPackageEndpointTestKit.CtyBytes.Skip(2).Take(4).ToArray(),
            bytes,
            "AC2：206 必须返回请求的那一段字节");

        var range = response.Content.Headers.ContentRange;
        Assert.IsNotNull(range, "AC2：206 必须带 Content-Range");
        Assert.AreEqual(2, range!.From, "AC2：Content-Range 起点");
        Assert.AreEqual(5, range.To, "AC2：Content-Range 终点");
        Assert.AreEqual((long)DataPackageEndpointTestKit.CtyBytes.Length, range.Length, "AC2：Content-Range 总长");
    }
}

// ---------------------------------------------------------------- AC3：/download 对数据包 409

/// <summary>AC3：<c>/download</c> 对数据包不再 500；program / config 行为不变。</summary>
[TestClass]
public sealed class AC3_DataPackageDownloadConflictTests
{
    [TestMethod]
    public async Task AC3_download_of_a_data_package_is_409_pointing_at_files()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);
        await DataPackageEndpointTestKit.PinDataAsync(harness, admin.Token, packageId);

        var response = await harness.GetAsync(DataPackageEndpointTestKit.DownloadPath(packageId), member.Token);
        var body = await response.Content.ReadAsStringAsync();

        Assert.AreEqual(
            HttpStatusCode.Conflict,
            response.StatusCode,
            $"AC3：kind=data 的 /download 必须是 409（不再 500 —— 数据包没有单一包体）。实际正文：{body}");
        StringAssert.Contains(body, "/files", "AC3：409 的消息必须指向 /files 端点");

        using var json = JsonDocument.Parse(body);
        Assert.AreEqual(JsonValueKind.Object, json.RootElement.ValueKind, "AC3：409 必须是仓库既有的 {{error}} JSON 形状");
        Assert.IsFalse(
            string.IsNullOrWhiteSpace(json.RootElement.GetProperty("error").GetString()),
            "AC3：409 必须带 error 字段");

        Assert.IsFalse(
            body.Contains("包体文件缺失", StringComparison.Ordinal),
            "AC3：不得复用旧的误导性 500 消息");
        Assert.IsFalse(
            body.Contains(harness.DataDir, StringComparison.Ordinal),
            "AC3：错误正文不得泄漏服务器绝对路径");
    }

    [TestMethod]
    public async Task AC3_program_and_config_downloads_are_unchanged()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();
        var programBytes = Encoding.UTF8.GetBytes("program payload must round-trip byte for byte");
        var configBytes = Encoding.UTF8.GetBytes("config payload must round-trip byte for byte");

        var program = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "program", "1.0.10715", programBytes));
        var config = await ServerHarness.ReadAsync<UploadResponse>(
            await harness.UploadPackageAsync(admin.Token, "config", "v3", configBytes, filename: "club-shared-v3.ini"));

        var programResponse = await harness.GetAsync(DataPackageEndpointTestKit.DownloadPath(program.Id), admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, programResponse.StatusCode, "AC3：program 下载行为一字不变（200）");
        CollectionAssert.AreEqual(programBytes, await programResponse.Content.ReadAsByteArrayAsync());

        var configResponse = await harness.GetAsync(DataPackageEndpointTestKit.DownloadPath(config.Id), admin.Token);
        Assert.AreEqual(HttpStatusCode.OK, configResponse.StatusCode, "AC3：409 分支不得外溢到 config");
        CollectionAssert.AreEqual(configBytes, await configResponse.Content.ReadAsByteArrayAsync());
        StringAssert.Contains(
            configResponse.Content.Headers.ContentDisposition!.ToString(),
            "club-shared-v3.ini",
            "AC3：config 下载仍要带自己的文件名");
    }
}

// ---------------------------------------------------------------- AC4：state.files[] 结构化

/// <summary>AC4：<c>GET /api/state</c> 的 <c>files[]</c> 是对象数组，不再是空格拼接字符串。</summary>
[TestClass]
public sealed class AC4_StateFilesContractTests
{
    [TestMethod]
    public async Task AC4_state_files_are_objects_with_filename_and_sha256()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);
        await DataPackageEndpointTestKit.PinDataAsync(harness, admin.Token, packageId);

        var response = await harness.GetAsync("/api/state", member.Token);
        var body = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, "AC4：/api/state 必须 200");

        using var json = JsonDocument.Parse(body);
        var data = json.RootElement.GetProperty("data");
        Assert.AreEqual(JsonValueKind.Object, data.ValueKind, "AC4：pin 之后 data 指针必须非 null");

        var files = data.GetProperty("files");
        Assert.AreEqual(JsonValueKind.Array, files.ValueKind, "AC4：files[] 必须是数组");
        var entries = files.EnumerateArray().ToArray();
        Assert.AreEqual(2, entries.Length, "AC4：被 pin 的那一代的两个成员都必须出现");

        // 对象数组 = 结构化契约；若还是 "<filename> <sha256>" 字符串，第一句就红
        DataPackageEndpointTestKit.AssertFileEntry(
            entries[0], "MASTER.SCP", ServerHarness.Sha256Hex(DataPackageEndpointTestKit.ScpBytes), "AC4");
        DataPackageEndpointTestKit.AssertFileEntry(
            entries[1], "wl_cty.dat", ServerHarness.Sha256Hex(DataPackageEndpointTestKit.CtyBytes), "AC4");
    }
}

// ---------------------------------------------------------------- AC5：授权一致

/// <summary>AC5：三个端点都挂 RequireDeviceFilter（与既有包端点同样的拒绝）。</summary>
[TestClass]
public sealed class AC5_DataPackageAuthTests
{
    [TestMethod]
    public async Task AC5_all_three_package_endpoints_reject_a_missing_token()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);
        var ctySha = ServerHarness.Sha256Hex(DataPackageEndpointTestKit.CtyBytes);

        var manifest = await harness.GetAsync(DataPackageEndpointTestKit.FilesPath(packageId), token: null);
        Assert.AreEqual(HttpStatusCode.Unauthorized, manifest.StatusCode, "AC5：/files 无令牌必须 401");

        var memberBytes = await harness.GetAsync(DataPackageEndpointTestKit.MemberPath(packageId, ctySha), token: null);
        Assert.AreEqual(HttpStatusCode.Unauthorized, memberBytes.StatusCode, "AC5：/files/{sha256} 无令牌必须 401");

        var download = await harness.GetAsync(DataPackageEndpointTestKit.DownloadPath(packageId), token: null);
        Assert.AreEqual(HttpStatusCode.Unauthorized, download.StatusCode, "AC5：/download 无令牌必须 401");
    }

    [TestMethod]
    public async Task AC5_revoked_device_is_rejected_on_the_new_endpoints()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);
        var ctySha = ServerHarness.Sha256Hex(DataPackageEndpointTestKit.CtyBytes);

        var revoke = await harness.Client.SendAsync(
            harness.NewRequest(HttpMethod.Delete, $"/api/admin/devices/{member.DeviceId}", admin.Token));
        Assert.AreEqual(HttpStatusCode.OK, revoke.StatusCode, "前提：撤销成员设备应当成功");

        var manifest = await harness.GetAsync(DataPackageEndpointTestKit.FilesPath(packageId), member.Token);
        Assert.AreEqual(HttpStatusCode.Unauthorized, manifest.StatusCode, "AC5：被撤销设备打 /files 必须 401（D11）");

        var memberBytes = await harness.GetAsync(
            DataPackageEndpointTestKit.MemberPath(packageId, ctySha), member.Token);
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            memberBytes.StatusCode,
            "AC5：被撤销设备打 /files/{sha256} 必须 401（不是 200、不是 500）");
    }
}

// ---------------------------------------------------------------- AC6：端到端一致性

/// <summary>AC6：清单说的 sha256 与能下载到的字节必须一致（把两条端点钉在一起）。</summary>
[TestClass]
public sealed class AC6_DataPackageEndToEndTests
{
    [TestMethod]
    public async Task AC6_downloaded_member_bytes_match_the_listed_sha256()
    {
        await using var stub = StubHttpServer.Start(DataPackageEndpointTestKit.Handler());
        await using var harness = await DataPackageEndpointTestKit.StartWithStubAsync(stub);
        var admin = await harness.EnrollAdminAsync();
        var member = await DataPackageEndpointTestKit.EnrollMemberAsync(harness, admin);
        var packageId = await DataPackageEndpointTestKit.CreateDataPackageAsync(harness, admin.Token);

        var manifestResponse = await harness.GetAsync(DataPackageEndpointTestKit.FilesPath(packageId), member.Token);
        Assert.AreEqual(HttpStatusCode.OK, manifestResponse.StatusCode, "AC6：先要能从清单端点拿到清单");

        using var json = JsonDocument.Parse(await manifestResponse.Content.ReadAsStringAsync());
        var entries = json.RootElement.EnumerateArray().ToArray();
        Assert.AreEqual(2, entries.Length, "AC6：两成员数据包必须回报两项");

        var expectedByFilename = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["wl_cty.dat"] = DataPackageEndpointTestKit.CtyBytes,
            ["MASTER.SCP"] = DataPackageEndpointTestKit.ScpBytes,
        };

        foreach (var entry in entries)
        {
            var filename = entry.GetProperty("filename").GetString()!;
            var sha256 = entry.GetProperty("sha256").GetString()!;

            var response = await harness.GetAsync(
                DataPackageEndpointTestKit.MemberPath(packageId, sha256), member.Token);
            Assert.AreEqual(
                HttpStatusCode.OK,
                response.StatusCode,
                $"AC6：清单里的 {filename}（sha256={sha256}）必须能逐个下载");

            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.AreEqual(sha256, ServerHarness.Sha256Hex(bytes), $"AC6：{filename} 下载字节的 sha256 必须等于清单值");
            CollectionAssert.AreEqual(expectedByFilename[filename], bytes, $"AC6：{filename} 的字节必须是那一份");
            StringAssert.Contains(
                response.Content.Headers.ContentDisposition!.ToString(), filename, $"AC6：{filename} 的响应要带自己的文件名");
        }
    }
}
