using ClubN1MM.Client.Installer;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// 缓存路径规则 + sha256 工具（AC1 的落点：<c>%LOCALAPPDATA%\ClubN1MM\cache\&lt;sha256&gt;.exe</c>）。
/// </summary>
[TestClass]
public sealed class InstallerCacheTests
{
    [TestMethod]
    public void AC1_cache_root_is_localappdata_clubn1mm_cache()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.AreEqual(Path.Combine(localAppData, "ClubN1MM", "cache"), InstallerCache.DefaultRoot);
        Assert.AreEqual(InstallerCache.DefaultRoot, new InstallerCache().Root, "默认构造应落到票面路径");
    }

    [TestMethod]
    public void AC1_cached_package_path_is_sha256_dot_exe_normalized_to_lowercase()
    {
        var cache = new InstallerCache(@"C:\cache-root");
        var upper = new string('A', 64);

        Assert.AreEqual(Path.Combine(@"C:\cache-root", new string('a', 64) + ".exe"), cache.PathForSha256(upper));
        Assert.AreEqual(
            Path.Combine(@"C:\cache-root", new string('a', 64) + ".exe.part"),
            cache.PartialPathForSha256(upper),
            "下载中途文件必须与正式文件可区分（校验通过才改名）");
    }

    [TestMethod]
    public void AC2_malformed_sha256_is_rejected_before_any_path_is_built()
    {
        var cache = new InstallerCache(@"C:\cache-root");

        foreach (var bad in new[] { "", "abc", "../../evil", @"..\..\evil", new string('g', 64), new string('a', 63), new string('a', 65) })
        {
            Assert.ThrowsException<ArgumentException>(
                () => cache.PathForSha256(bad),
                $"非法 sha256 必须被拒绝（它会被拼进文件名）：{bad}");
        }
    }

    [TestMethod]
    public void EnsureRoot_creates_the_injected_directory()
    {
        using var temp = new TempRoot("cache");
        var root = temp.Combine("nested/cache");
        var cache = new InstallerCache(root);

        Assert.AreEqual(root, cache.EnsureRoot());
        Assert.IsTrue(Directory.Exists(root));
    }

    [TestMethod]
    public void Sha256_of_file_matches_the_known_vector_for_abc()
    {
        using var temp = new TempRoot("sha");
        var path = temp.Combine("abc.bin");
        File.WriteAllText(path, "abc");

        Assert.AreEqual(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Sha256Hex.OfFile(path));
    }

    [TestMethod]
    public void Sha256_IsWellFormed_accepts_only_64_hex_chars()
    {
        Assert.IsTrue(Sha256Hex.IsWellFormed(new string('0', 64)));
        Assert.IsTrue(Sha256Hex.IsWellFormed(new string('F', 64)));
        Assert.IsFalse(Sha256Hex.IsWellFormed(null));
        Assert.IsFalse(Sha256Hex.IsWellFormed(string.Empty));
        Assert.IsFalse(Sha256Hex.IsWellFormed(new string('0', 63)));
        Assert.IsFalse(Sha256Hex.IsWellFormed(new string('0', 65)));
        Assert.IsFalse(Sha256Hex.IsWellFormed(new string('z', 64)));
        Assert.IsFalse(Sha256Hex.IsWellFormed(new string('0', 63) + "/"));
    }

    [TestMethod]
    public void Sha256_Matches_is_case_insensitive_but_never_a_prefix_match()
    {
        var lower = new string('a', 63) + "b";
        var upper = new string('A', 63) + "B";

        Assert.IsTrue(Sha256Hex.Matches(lower, upper));
        Assert.IsFalse(Sha256Hex.Matches(lower, new string('a', 64)), "不能把前缀相同当成同一份内容");
        Assert.IsFalse(Sha256Hex.Matches(lower, null!));
    }

    [TestMethod]
    public void AC1_download_uri_keeps_the_base_path_prefix_and_carries_the_package_id()
    {
        var id = Guid.Parse("aaaaaaaa-1111-2222-3333-444444444444");

        Assert.AreEqual(
            $"http://127.0.0.1:8080/api/packages/{id:D}/download",
            HttpProgramPackageSource.BuildDownloadUri(new Uri("http://127.0.0.1:8080"), id).ToString());

        // D5：部署者可能把服务挂在 /club 下 —— 前缀必须保留（与 ApiClient.BuildEndpoint 同规则）
        Assert.AreEqual(
            $"http://127.0.0.1:8080/club/api/packages/{id:D}/download",
            HttpProgramPackageSource.BuildDownloadUri(new Uri("http://127.0.0.1:8080/club"), id).ToString());
    }

    [TestMethod]
    public async Task Download_without_device_token_is_refused_instead_of_sent_anonymously()
    {
        using var source = new HttpProgramPackageSource(new Uri("http://127.0.0.1:9"), deviceToken: null);
        using var destination = new MemoryStream();

        await Assert.ThrowsExceptionAsync<InvalidOperationException>(
            () => source.DownloadToAsync(new PackageRef(Guid.NewGuid(), "1.0.11469", new string('a', 64), 1), destination));
    }

    [TestMethod]
    public async Task Download_reports_a_non_success_status_instead_of_silently_writing_nothing()
    {
        using var server = new LoopbackHttpServer(_ => CannedResponse.Status(404, "{\"error\":\"包不存在\"}"));
        using var source = new HttpProgramPackageSource(server.BaseAddress, "token-123");
        using var destination = new MemoryStream();

        var error = await Assert.ThrowsExceptionAsync<PackageDownloadException>(
            () => source.DownloadToAsync(new PackageRef(Guid.NewGuid(), "1.0.11469", new string('a', 64), 1), destination));

        Assert.AreEqual(System.Net.HttpStatusCode.NotFound, error.StatusCode);
        Assert.AreEqual(0, destination.Length, "失败时不应留下半截字节");
        Assert.AreEqual("Bearer token-123", server.Requests[0].Header("Authorization"));
    }
}
