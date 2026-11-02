using System.Text;
using ClubN1MM.Client.Installer;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// 下载 + 校验（AC1 的落点 / AC2 的核心）：缓存里只有"sha256 与服务器声明一致"的文件，
/// 不一致的字节**绝不**留下可安装的文件。
/// </summary>
[TestClass]
public sealed class InstallerPackageCacheTests
{
    [TestMethod]
    public async Task AC1_download_lands_at_cache_sha256_exe_and_the_bytes_match()
    {
        using var temp = new TempRoot("cache-ok");
        var bytes = TestPackages.Bytes(2048);
        var package = TestPackages.Package(bytes);
        var cache = new InstallerCache(temp.Combine("cache"));
        var source = new FakeByteSource(bytes);

        var result = await new ProgramPackageCache(cache, source).EnsureVerifiedAsync(package);

        Assert.IsTrue(result.Success, result.Detail);
        Assert.AreEqual(PackageCacheReason.Downloaded, result.Reason);
        Assert.AreEqual(cache.PathForSha256(package.Sha256), result.Path);
        Assert.AreEqual(package.Sha256 + ".exe", Path.GetFileName(result.Path!));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(result.Path!));
        Assert.IsFalse(File.Exists(cache.PartialPathForSha256(package.Sha256)), "校验通过后不该留下 .part");
    }

    [TestMethod]
    public async Task AC2_hash_mismatch_discards_the_download_and_leaves_nothing_installable()
    {
        using var temp = new TempRoot("cache-mismatch");
        var declared = TestPackages.Bytes(2048, 'A');
        var actuallyServed = TestPackages.Bytes(2048, 'B');
        var package = TestPackages.Package(declared); // 声明 A 的 sha，实际收到 B
        var cache = new InstallerCache(temp.Combine("cache"));
        var source = new FakeByteSource(actuallyServed);

        var result = await new ProgramPackageCache(cache, source).EnsureVerifiedAsync(package);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(PackageCacheReason.HashMismatch, result.Reason);
        Assert.IsNull(result.Path);
        StringAssert.Contains(result.Detail, TestPackages.Sha256(actuallyServed), "诊断里要带实测哈希，便于排查");
        StringAssert.Contains(result.Detail, "未进入安装");

        Assert.IsFalse(File.Exists(cache.PathForSha256(package.Sha256)), "校验不符的文件不得落到 .exe");
        Assert.IsFalse(File.Exists(cache.PartialPathForSha256(package.Sha256)), "校验不符的 .part 必须删掉");
        Assert.AreEqual(0, Directory.GetFiles(cache.Root).Length, "缓存目录应干净");
    }

    [TestMethod]
    public async Task AC2_malformed_sha256_is_refused_before_any_byte_is_downloaded()
    {
        using var temp = new TempRoot("cache-badsha");
        var bytes = TestPackages.Bytes(256);
        var cache = new InstallerCache(temp.Combine("cache"));
        var source = new FakeByteSource(bytes);
        var package = new ClubN1MM.Shared.PackageRef(Guid.NewGuid(), "1.0.11469", @"..\..\evil", bytes.Length);

        var result = await new ProgramPackageCache(cache, source).EnsureVerifiedAsync(package);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(PackageCacheReason.InvalidSha256, result.Reason);
        Assert.AreEqual(0, source.Calls, "形状非法时连下载都不该发起");
    }

    [TestMethod]
    public async Task AC2_second_fetch_reuses_the_verified_cache_without_downloading()
    {
        using var temp = new TempRoot("cache-hit");
        var bytes = TestPackages.Bytes(1024);
        var package = TestPackages.Package(bytes);
        var cache = new InstallerCache(temp.Combine("cache"));
        var source = new FakeByteSource(bytes);
        var sut = new ProgramPackageCache(cache, source);

        var first = await sut.EnsureVerifiedAsync(package);

        // 第一次之后换掉"服务端"的字节：若第二次真去下载，就会拿到别的字节而失败
        source.Bytes = TestPackages.Bytes(1024, 'Z');

        var second = await sut.EnsureVerifiedAsync(package);

        Assert.IsTrue(first.Success, first.Detail);
        Assert.IsTrue(second.Success, second.Detail);
        Assert.AreEqual(PackageCacheReason.CachedVerified, second.Reason);
        Assert.AreEqual(1, source.Calls, "命中缓存就不该再下第二遍");
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(second.Path!));
    }

    [TestMethod]
    public async Task AC2_a_corrupted_cached_file_is_discarded_and_refetched()
    {
        using var temp = new TempRoot("cache-corrupt");
        var bytes = TestPackages.Bytes(1024);
        var package = TestPackages.Package(bytes);
        var cache = new InstallerCache(temp.Combine("cache"));
        cache.EnsureRoot();

        // 缓存里躺着一份大小相同但内容不同的文件（磁盘损坏/上次被截断的现场）
        var target = cache.PathForSha256(package.Sha256);
        File.WriteAllBytes(target, TestPackages.Bytes(1024, 'Q'));

        var source = new FakeByteSource(bytes);
        var result = await new ProgramPackageCache(cache, source).EnsureVerifiedAsync(package);

        Assert.IsTrue(result.Success, result.Detail);
        Assert.AreEqual(PackageCacheReason.Downloaded, result.Reason, "坏缓存必须重下，而不是拿去安装");
        Assert.AreEqual(1, source.Calls);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(target));
    }

    [TestMethod]
    public async Task AC2_size_mismatch_is_rejected_and_discarded()
    {
        using var temp = new TempRoot("cache-size");
        var bytes = TestPackages.Bytes(512);
        var package = TestPackages.Package(bytes, size: 9999); // 服务器声明的字节数与实际不符
        var cache = new InstallerCache(temp.Combine("cache"));

        var result = await new ProgramPackageCache(cache, new FakeByteSource(bytes)).EnsureVerifiedAsync(package);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(PackageCacheReason.SizeMismatch, result.Reason);
        Assert.IsFalse(File.Exists(cache.PathForSha256(package.Sha256)));
    }

    [TestMethod]
    public async Task AC2_download_failure_reports_the_reason_and_leaves_no_partial_file()
    {
        using var temp = new TempRoot("cache-dl-fail");
        var package = TestPackages.Package(TestPackages.Bytes(128));
        var cache = new InstallerCache(temp.Combine("cache"));
        var source = new FakeByteSource([]) { Failure = new HttpRequestException("连接被重置") };

        var result = await new ProgramPackageCache(cache, source).EnsureVerifiedAsync(package);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(PackageCacheReason.DownloadFailed, result.Reason);
        StringAssert.Contains(result.Detail, "连接被重置");
        Assert.IsFalse(File.Exists(cache.PartialPathForSha256(package.Sha256)));
        Assert.IsFalse(File.Exists(cache.PathForSha256(package.Sha256)));
    }

    [TestMethod]
    public async Task AC1_download_over_real_http_writes_the_verified_file_under_the_typed_path()
    {
        using var temp = new TempRoot("cache-http");
        var bytes = TestPackages.Bytes(4096, 'H');
        var packageId = Guid.NewGuid();
        var package = new ClubN1MM.Shared.PackageRef(packageId, "1.0.11469", TestPackages.Sha256(bytes), bytes.Length);

        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(Encoding.ASCII.GetString(bytes)));
        using var source = new HttpProgramPackageSource(server.BaseAddress, "token-http");

        var cache = new InstallerCache(temp.Combine("cache"));
        var result = await new ProgramPackageCache(cache, source).EnsureVerifiedAsync(package);

        Assert.IsTrue(result.Success, result.Detail);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(result.Path!));
        Assert.AreEqual(1, server.Requests.Count);
        Assert.AreEqual($"/api/packages/{packageId:D}/download", server.Requests[0].Target);
        Assert.AreEqual("Bearer token-http", server.Requests[0].Header("Authorization"));
    }
}
