using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Data;

/// <summary>一次抓取检查的结局（T8）。只有 <see cref="NewVersion"/> 会写入新版本；其余都不动已有版本。</summary>
public enum DataRefreshStatus
{
    /// <summary>拿到并通过校验，且内容确实是新的 → 落盘 + 写 <c>data_sources</c> + 审计。</summary>
    NewVersion,

    /// <summary>ETag 命中（304）或内容 sha256 未变 → 不落盘、不产生新版本（AC3 短路）。</summary>
    Unchanged,

    /// <summary>拿到的内容校验串不过（AC2）→ **拒绝入库**；已有版本原样保留。</summary>
    Rejected,

    /// <summary>网络/HTTP 层失败或响应体超限：不是数据问题，不改任何状态。</summary>
    Failed,
}

/// <summary>一次抓取检查的结果。</summary>
/// <param name="DataPackageId">
/// 有新内容时被组装/命中的 <c>kind=data</c> 包；其余情况为 <c>null</c>（T11 AC3）。
/// </param>
/// <param name="DataPackageCreated">
/// 本次是否**新插入**了 <c>kind=data</c> 包（<c>false</c> 表示复用已有包或没有组装）。
/// </param>
public sealed record DataRefreshResult(
    DataFile File,
    DataRefreshStatus Status,
    string? Version,
    string? Sha256,
    string Reason,
    Guid? DataPackageId = null,
    bool DataPackageCreated = false);

/// <summary>
/// 服务端数据包抓取（T8 / D17）。**只**处理 <c>wl_cty.dat</c> 与 <c>MASTER.SCP</c> 两份。
///
/// <para>流程：取规格（URL 来自配置）→ 有 ETag 就带 <c>If-None-Match</c> → 304 直接短路 →
/// 否则读正文、算 sha256、与已有版本比 → 校验串把关 → 落 <see cref="BlobStore"/> + 写
/// <see cref="DataSourcesRepository"/> + 落 <c>data.fetch</c> 审计。</para>
///
/// <para>T8 只交付引擎；T11 把它接进线上：<see cref="ServerApp"/> 里单例注册，
/// 由 <c>POST /api/admin/data/refresh</c> 触发。定时触发仍未做（留给定时检查的票）。</para>
/// </summary>
public sealed class DataPackageService : IDisposable
{
    /// <summary>审计动作名：每次抓取检查一条（含 new / unchanged / rejected）。</summary>
    public const string FetchAuditAction = "data.fetch";

    /// <summary>审计动作名：组装出一代新的 <c>kind=data</c> 包时一条（T11 AC3）。</summary>
    public const string PackageAuditAction = "data.package";

    /// <summary>响应体上限：真实文件是 75 KB / 359 KB，16 MiB 只用来挡住失控的上游。</summary>
    public const long MaxResponseBytes = 16L * 1024 * 1024;

    /// <summary>
    /// 状态的**线上/审计词表**（T11 AC2）。枚举名是代码内的（<see cref="DataRefreshStatus.NewVersion"/>），
    /// 对外一律用这里的四个词：<c>new</c> / <c>unchanged</c> / <c>rejected</c> / <c>failed</c>。
    /// 与 <c>data.fetch</c> 审计里已有的取值保持一致，避免同一件事有两种说法。
    /// </summary>
    public static string StatusToText(DataRefreshStatus status) => status switch
    {
        DataRefreshStatus.NewVersion => "new",
        DataRefreshStatus.Unchanged => "unchanged",
        DataRefreshStatus.Rejected => "rejected",
        _ => "failed",
    };

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    private readonly ServerOptions _options;
    private readonly DataSourcesRepository _sources;
    private readonly BlobStore _blobs;
    private readonly AuditRepository _audit;
    private readonly TimeProvider _clock;
    private readonly PackageRepository? _packages;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public DataPackageService(
        ServerOptions options,
        DataSourcesRepository sources,
        BlobStore blobs,
        AuditRepository audit,
        TimeProvider clock,
        PackageRepository? packages = null,
        HttpClient? http = null)
    {
        _options = options;
        _sources = sources;
        _blobs = blobs;
        _audit = audit;
        _clock = clock;
        _packages = packages;
        _ownsHttp = http is null;
        _http = http ?? CreateDefaultHttpClient();
    }

    /// <summary>当前记录（T7/运维读取用；不存在返回 <c>null</c>）。</summary>
    public DataSourceRecord? GetState(DataFile file) =>
        _sources.Get(DataFileCatalog.For(file, _options).Name);

    /// <summary>检查一份数据源。</summary>
    public async Task<DataRefreshResult> RefreshAsync(DataFile file, CancellationToken cancellationToken = default)
    {
        var spec = DataFileCatalog.For(file, _options);
        var existing = _sources.Get(spec.Name);
        var now = _clock.GetUtcNow();

        using var request = new HttpRequestMessage(HttpMethod.Get, spec.Url);

        // AC3：服务端存了 ETag 就带上，让上游有机会用 304 免掉正文传输。
        if (existing is not null && existing.Etag.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", existing.Etag);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException)
                                   && !cancellationToken.IsCancellationRequested)
        {
            // 网络问题不是数据问题：不改任何状态，也不写审计（避免上游长时间不可达时刷满审计表）
            return new DataRefreshResult(file, DataRefreshStatus.Failed, null, null, "抓取失败：" + ex.Message);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                if (existing is null)
                {
                    // 我们只在有记录时才会带 If-None-Match；上游凭空回 304 属于异常，不当作"未变"
                    return new DataRefreshResult(
                        file, DataRefreshStatus.Failed, null, null, "上游返回 304，但服务端没有该数据源的记录");
                }

                _sources.Touch(spec.Name, ReadEtag(response) ?? existing.Etag, now);
                Audit(spec, now, "unchanged", existing.Version, existing.Sha256, existing.Size, "上游返回 304 Not Modified");

                // 内容没变，但"这一代包"可能还没落过（例如 T8 时期已抓过、T11 之后才升级上来的库）：
                // 组装是幂等的，这里顺手补齐并回显同一个包 id。
                var (notModifiedPackageId, notModifiedCreated) = RecordDistribution(now);

                return new DataRefreshResult(
                    file,
                    DataRefreshStatus.Unchanged,
                    existing.Version,
                    existing.Sha256,
                    "ETag 未变（304）",
                    notModifiedPackageId,
                    notModifiedCreated);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new DataRefreshResult(
                    file, DataRefreshStatus.Failed, null, null, $"上游返回 HTTP {(int)response.StatusCode}");
            }

            var body = await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
            if (body is null)
            {
                return new DataRefreshResult(
                    file, DataRefreshStatus.Failed, null, null, $"响应体超过上限 {MaxResponseBytes} 字节");
            }

            var sha256 = Sha256Hex(body);

            // 上游忽略 If-None-Match（或压根没给 ETag）时的兜底：内容哈希一致 = 没有新版本。
            if (existing is not null && string.Equals(existing.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                _sources.Touch(spec.Name, ReadEtag(response) ?? existing.Etag, now);
                Audit(spec, now, "unchanged", existing.Version, sha256, body.Length, "内容 sha256 未变");

                var (samePackageId, sameCreated) = RecordDistribution(now);

                return new DataRefreshResult(
                    file,
                    DataRefreshStatus.Unchanged,
                    existing.Version,
                    sha256,
                    "内容 sha256 未变",
                    samePackageId,
                    sameCreated);
            }

            // AC2：校验串把关。**先校验再落盘** —— 不过就什么都不写（拒绝入库）。
            var content = Encoding.UTF8.GetString(body);
            if (!DataFileCatalog.TryReadVersion(spec, content, out var version))
            {
                Audit(spec, now, "rejected", null, sha256, body.Length, spec.Expectation);
                return new DataRefreshResult(file, DataRefreshStatus.Rejected, null, sha256, spec.Expectation);
            }

            var (storedSha256, size) = await _blobs
                .SaveAsync(new MemoryStream(body, writable: false), cancellationToken)
                .ConfigureAwait(false);

            var record = new DataSourceRecord(
                spec.Name,
                spec.Url,
                ReadEtag(response) ?? Quote(sha256), // 上游没给 ETag：用内容哈希合成强校验器，下次仍能短路
                storedSha256,
                version,
                size,
                spec.Filename,
                now,
                now);

            _sources.Upsert(record);
            Audit(spec, now, "new", version, storedSha256, size, null);

            // AC3：新内容入库后，尝试组装（或命中）该代数据包。抓取失败/被拒绝的路径根本到不了这里，
            // 所以那两种结局不可能动 packages 行，更不可能动推荐指针（AC5）。
            var (dataPackageId, dataPackageCreated) = RecordDistribution(now);

            return new DataRefreshResult(
                file,
                DataRefreshStatus.NewVersion,
                version,
                storedSha256,
                "已入库",
                dataPackageId,
                dataPackageCreated);
        }
    }

    /// <summary>依次检查全部分数据源。</summary>
    public async Task<IReadOnlyList<DataRefreshResult>> RefreshAllAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<DataRefreshResult>();
        foreach (var file in DataFileCatalog.All)
        {
            results.Add(await RefreshAsync(file, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    /// <summary>
    /// AC3：内容有变之后组装「一代数据分发单元」，并保证 <c>kind=data</c> 只有**一条**行代表这一代。
    /// <list type="bullet">
    ///   <item>两份 <c>data_sources</c> 都在才组装（半套单元不落包）；</item>
    ///   <item>单元摘要已存在则直接命中，不再重复落行（同样的两份内容 = 同一代包）；</item>
    ///   <item><c>uploaded_by</c> 用 <see cref="PackageRepository.SystemUploaderId"/>：服务端自抓没有设备身份，见该常量注释。</item>
    /// </list>
    /// </summary>
    private (Guid? PackageId, bool Created) RecordDistribution(DateTimeOffset now)
    {
        if (_packages is null)
        {
            return (null, false);
        }

        var unit = DataPackageUnits.TryBuild(_sources, _options);
        if (unit is null)
        {
            return (null, false);
        }

        var existing = _packages.FindBySha256(unit.Sha256);
        if (existing is not null)
        {
            return (existing.Id, false);
        }

        var package = _packages.InsertWithFiles(
            PackageKind.Data,
            unit.Version,
            unit.Sha256,
            unit.Size,
            unit.Filename,
            unit.Notes,
            unit.Files,
            PackageRepository.SystemUploaderId,
            now);

        _audit.Append(
            null,
            PackageAuditAction,
            JsonSerializer.Serialize(
                new
                {
                    package_id = package.Id,
                    kind = package.Kind,
                    version = package.Version,
                    sha256 = package.Sha256,
                    size = package.Size,
                    files = unit.Files.Select(item => new { filename = item.Filename, sha256 = item.Sha256 }),
                    uploaded_by = PackageRepository.SystemUploaderId,
                    at = now,
                },
                ClubJson.Options),
            now);

        return (package.Id, true);
    }

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = DefaultTimeout };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ClubN1MM-Server/1.0");
        return client;
    }

    /// <summary>读正文，超过 <see cref="MaxResponseBytes"/> 返回 <c>null</c>（不区分"超限"与"空"以外的情况）。</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is { } declared && declared > MaxResponseBytes)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long total = 0;

        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > MaxResponseBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// 取上游的 ETag 原文。优先用解析后的强/弱校验器（会带上引号，符合 If-None-Match 语法）；
    /// 上游发了不合规范、解析不了的裸值就原样保留，交给下一轮由 sha256 兜底。
    /// </summary>
    private static string? ReadEtag(HttpResponseMessage response)
    {
        if (response.Headers.ETag is { } parsed)
        {
            return parsed.ToString();
        }

        return response.Headers.TryGetValues("ETag", out var values)
            ? values.FirstOrDefault()?.Trim()
            : null;
    }

    private static string Quote(string value) => "\"" + value + "\"";

    private static string Sha256Hex(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>
    /// AC5：把"这一版是哪来的"写进审计 —— 来源 URL、抓取时间、校验串版本、sha256。
    /// 服务端自身动作，没有设备身份，<c>device_id</c> 为 null。
    /// </summary>
    private void Audit(
        DataFileSpec spec,
        DateTimeOffset at,
        string status,
        string? version,
        string? sha256,
        long? size,
        string? reason) =>
        _audit.Append(
            null,
            FetchAuditAction,
            JsonSerializer.Serialize(
                new
                {
                    source = spec.Name,
                    filename = spec.Filename,
                    url = spec.Url,
                    status,
                    version,
                    sha256,
                    size,
                    at,
                    reason,
                },
                ClubJson.Options),
            at);
}
