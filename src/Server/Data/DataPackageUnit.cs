using System.Security.Cryptography;
using System.Text;

namespace ClubN1MM.Server.Data;

/// <summary>
/// 一代**数据分发单元**（T11 AC3）：由 <c>data_sources</c> 当前的两份文件组合而成的一个发布单元。
///
/// <para>为什么是「一个单元」而不是「两份文件各一条 <c>packages</c> 行」：
/// <c>kind=data</c> 只有一个推荐指针（SPEC §3.1），若两份文件各落一条，
/// 另一份永远不可能被指针指到，在 <c>GET /api/state</c> 里彻底不可见（D16 / SPEC §3.2「一个 data 包 + files[]」）。</para>
///
/// <para><see cref="Sha256"/> 是**单元摘要**（对两份文件的 filename+sha256 做域分隔哈希），
/// 用来让「同样的两份内容 = 同一代包」可幂等命中，而不是拿某一份文件的 sha 冒充。</para>
/// </summary>
public sealed record DataPackageUnit(
    string Version,
    string Sha256,
    long Size,
    string Filename,
    string Notes,
    IReadOnlyList<PackageFile> Files);

/// <summary>把 <c>data_sources</c> 的当前行组装成 <see cref="DataPackageUnit"/>。</summary>
public static class DataPackageUnits
{
    /// <summary>单元摘要的域分隔前缀：避免与真实文件 sha256 / 其它 kind 的包发生同值。</summary>
    private const string DigestDomain = "clubn1mm:data-unit:v1";

    /// <summary>
    /// 组装当前一代。**两份都齐**才返回单元；只抓过一份时返回 <c>null</c> ——
    /// 半套数据包会让客户端拿到残缺的分发单元（本票对 AC3 字面的有意偏离，见证据）。
    /// </summary>
    public static DataPackageUnit? TryBuild(DataSourcesRepository sources, ServerOptions options)
    {
        var records = new List<DataSourceRecord>(DataFileCatalog.All.Count);

        foreach (var file in DataFileCatalog.All)
        {
            var record = sources.Get(DataFileCatalog.For(file, options).Name);
            if (record is null)
            {
                return null;
            }

            records.Add(record);
        }

        var files = records.Select(record => new PackageFile(record.Filename, record.Sha256)).ToList();
        var version = string.Join(";", records.Select(record => $"{record.Name}={record.Version}"));

        return new DataPackageUnit(
            version,
            Digest(files),
            records.Sum(record => record.Size),
            string.Join("+", records.Select(record => record.Filename)),
            "服务端抓取组装：" + version,
            files);
    }

    /// <summary>
    /// 单元摘要：<c>sha256("clubn1mm:data-unit:v1\n{filename}:{sha256}\n…")</c>。
    /// 输入按 <see cref="DataFileCatalog.All"/> 的顺序（调用方已保证），因此同内容必得同摘要。
    /// </summary>
    private static string Digest(IReadOnlyList<PackageFile> files)
    {
        var builder = new StringBuilder(DigestDomain);

        foreach (var file in files)
        {
            builder.Append('\n').Append(file.Filename).Append(':').Append(file.Sha256);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }
}
