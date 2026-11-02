using ClubN1MM.Shared;

namespace ClubN1MM.Client.Installer;

/// <summary>取包结论的原因（进日志/UI 用的机器可判值，别用字符串比）。</summary>
public enum PackageCacheReason
{
    /// <summary>缓存里已有且校验通过，没有下载。</summary>
    CachedVerified,

    /// <summary>下载并校验通过。</summary>
    Downloaded,

    /// <summary>服务器下发的 sha256 不是 64 位十六进制 → 连文件都不落。</summary>
    InvalidSha256,

    /// <summary>下载到的字节与声明的 sha256 不符 → 已丢弃（AC2）。</summary>
    HashMismatch,

    /// <summary>下载到的字节数与声明不符 → 已丢弃。</summary>
    SizeMismatch,

    /// <summary>HTTP/网络层失败。</summary>
    DownloadFailed,

    /// <summary>本地文件系统失败（写不进缓存目录等）。</summary>
    IoFailed,
}

/// <summary>一次"确保缓存里有这个已校验的包"的结果。</summary>
public sealed record CacheFetchResult(bool Success, string? Path, PackageCacheReason Reason, string Detail)
{
    public static CacheFetchResult Ok(string path, PackageCacheReason reason, string detail)
        => new(true, path, reason, detail);

    public static CacheFetchResult Fail(PackageCacheReason reason, string detail)
        => new(false, null, reason, detail);
}

/// <summary>
/// 缓存的深模块：**保证"返回的路径上的文件，其 sha256 等于服务器声明的值"**。
///
/// 对外只有一件事 <see cref="EnsureVerifiedAsync"/>；对内自己决定：命中缓存就不再下载、
/// 但**命中也要重新算哈希**（缓存可能被截断/被改；"文件存在"不等于"内容正确"）。
/// 下载先写 <c>.part</c>，校验通过才改名为 <c>&lt;sha256&gt;.exe</c> ——
/// 这样安装步骤永远只会看见"校验通过的完整文件"，不会看到半截字节。
/// </summary>
public sealed class ProgramPackageCache
{
    private readonly InstallerCache _cache;
    private readonly IPackageByteSource _source;
    private readonly Action<string>? _log;

    public ProgramPackageCache(InstallerCache cache, IPackageByteSource source, Action<string>? log = null)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _log = log;
    }

    public async Task<CacheFetchResult> EnsureVerifiedAsync(
        PackageRef package,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);

        // ① 形状先判：非法 sha256 不拼路径、不下载（AC2 的前置条件）
        if (!Sha256Hex.IsWellFormed(package.Sha256))
        {
            return CacheFetchResult.Fail(
                PackageCacheReason.InvalidSha256,
                $"服务器下发的 sha256 不是 64 位十六进制：{package.Sha256 ?? "<null>"}；拒绝下载");
        }

        string target;
        string partial;
        try
        {
            _cache.EnsureRoot();
            target = _cache.PathForSha256(package.Sha256);
            partial = _cache.PartialPathForSha256(package.Sha256);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return CacheFetchResult.Fail(PackageCacheReason.IoFailed, $"缓存目录不可用：{ex.GetType().Name} {ex.Message}");
        }

        // ② 命中缓存：**照样重算哈希**（"存在"不是"正确"）
        var cached = TryVerifyExisting(package, target);
        if (cached is not null)
        {
            _log?.Invoke($"缓存命中且校验通过：{target}");
            return CacheFetchResult.Ok(target, PackageCacheReason.CachedVerified, $"缓存命中：{target}");
        }

        // ③ 下载到 .part
        TryDelete(partial);

        try
        {
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await _source.DownloadToAsync(package, file, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDelete(partial);
            throw;
        }
        catch (PackageDownloadException ex)
        {
            TryDelete(partial);
            return CacheFetchResult.Fail(PackageCacheReason.DownloadFailed, ex.Message);
        }
        catch (Exception ex)
        {
            TryDelete(partial);
            return CacheFetchResult.Fail(
                PackageCacheReason.DownloadFailed,
                $"下载包 {package.PackageId} 失败：{ex.GetType().Name} {ex.Message}");
        }

        // ④ 字节数（服务器给了 size 才比；0 当作未知）
        long actualSize;
        try
        {
            actualSize = new FileInfo(partial).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(partial);
            return CacheFetchResult.Fail(PackageCacheReason.IoFailed, $"读不到下载结果：{ex.Message}");
        }

        if (package.Size > 0 && actualSize != package.Size)
        {
            TryDelete(partial);
            return CacheFetchResult.Fail(
                PackageCacheReason.SizeMismatch,
                $"下载字节数 {actualSize} 与服务器声明 {package.Size} 不符；已丢弃，未进入安装");
        }

        // ⑤ sha256（AC2 的核心）
        string actual;
        try
        {
            actual = Sha256Hex.OfFile(partial);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(partial);
            return CacheFetchResult.Fail(PackageCacheReason.IoFailed, $"算不出下载文件的哈希：{ex.Message}");
        }

        if (!Sha256Hex.Matches(package.Sha256, actual))
        {
            TryDelete(partial);
            return CacheFetchResult.Fail(
                PackageCacheReason.HashMismatch,
                $"下载内容的 sha256={actual} 与服务器声明的 {Sha256Hex.Normalize(package.Sha256)} 不符；已丢弃，未进入安装");
        }

        // ⑥ 校验通过才落成正式文件名
        try
        {
            File.Move(partial, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(partial);
            return CacheFetchResult.Fail(PackageCacheReason.IoFailed, $"写入缓存失败：{ex.Message}");
        }

        _log?.Invoke($"下载并校验通过：{target}（{actualSize} B）");
        return CacheFetchResult.Ok(target, PackageCacheReason.Downloaded, $"下载并校验通过：{target}（{actualSize} B）");
    }

    /// <summary>缓存文件存在且内容正确 → 返回路径；否则 null（并清掉不可用的旧文件）。</summary>
    private string? TryVerifyExisting(PackageRef package, string target)
    {
        try
        {
            var info = new FileInfo(target);
            if (!info.Exists)
            {
                return null;
            }

            if (package.Size > 0 && info.Length != package.Size)
            {
                _log?.Invoke($"缓存文件大小不符（{info.Length} ≠ {package.Size}），丢弃重下");
                TryDelete(target);
                return null;
            }

            var actual = Sha256Hex.OfFile(target);
            if (!Sha256Hex.Matches(package.Sha256, actual))
            {
                _log?.Invoke($"缓存文件哈希不符（{actual}），丢弃重下");
                TryDelete(target);
                return null;
            }

            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"检查缓存失败：{ex.Message}");
            return null;
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"删除 {path} 失败：{ex.Message}");
        }
    }
}
