using System.Security.Cryptography;

namespace ClubN1MM.Server.Data;

/// <summary>
/// 包体存储：<c>&lt;dataDir&gt;/blobs/&lt;sha256&gt;</c>（SPEC §6）。
/// 数据库只存元数据，字节永远落在文件系统上。
/// </summary>
public sealed class BlobStore
{
    public BlobStore(string dataDir)
    {
        BlobsDirectory = Path.Combine(dataDir, "blobs");
        Directory.CreateDirectory(BlobsDirectory);
    }

    public string BlobsDirectory { get; }

    public string PathFor(string sha256) => Path.Combine(BlobsDirectory, sha256);

    public bool Exists(string sha256) => File.Exists(PathFor(sha256));

    /// <summary>
    /// 流式落盘并同时算 sha256。先写临时文件，算完再原子改名到 <c>&lt;sha256&gt;</c>；
    /// 同名已存在则直接丢弃临时文件（内容相同，天然幂等）。
    /// </summary>
    public async Task<(string Sha256, long Size)> SaveAsync(Stream source, CancellationToken cancellationToken)
    {
        var temporaryPath = Path.Combine(BlobsDirectory, ".upload-" + Guid.NewGuid().ToString("n"));
        long size = 0;

        try
        {
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using (var target = File.Create(temporaryPath))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        hash.AppendData(buffer, 0, read);
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        size += read;
                    }
                }

                var sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                var finalPath = PathFor(sha256);

                if (File.Exists(finalPath))
                {
                    File.Delete(temporaryPath);
                }
                else
                {
                    File.Move(temporaryPath, finalPath);
                }

                return (sha256, size);
            }
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 临时文件清理失败不值得再抛
        }
    }
}
