using System.Net;
using System.Net.Http.Headers;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Installer;

/// <summary>取包字节失败（非 2xx / 网络失败之外的显式错误）。</summary>
public sealed class PackageDownloadException : Exception
{
    public PackageDownloadException(HttpStatusCode statusCode, string message, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode StatusCode { get; }
}

/// <summary>
/// 包的字节来源（真正下字节的那一层）。
///
/// 分成接口而不是把 HTTP 写进缓存逻辑：缓存逻辑要测的是"校验、丢弃、原子改名"，
/// 不该被"对端是谁"绑住；回环服务器与假字节源都实现这一个接口。
/// </summary>
public interface IPackageByteSource
{
    /// <summary>把 <paramref name="package"/> 的字节流写进 <paramref name="destination"/>（不负责校验）。</summary>
    Task DownloadToAsync(PackageRef package, Stream destination, CancellationToken cancellationToken = default);
}

/// <summary>
/// HTTP 实现：<c>GET /api/packages/{id}/download</c>（SPEC §4，服务端支持 Range，本票不做续传）。
///
/// ⚠ 为什么不复用 <c>ApiClient</c>：它没有下载方法，而 <c>src/Client/Api/**</c> 属于只读区（本票不得改）。
/// 端点的拼接规则（**保留 base 的路径前缀**，部署者可能把服务挂在 <c>/club</c> 下，D5）与
/// <c>ApiClient.BuildEndpoint</c> 保持一致 —— 若以后 ApiClient 开放下载，应改为调用它，删掉这里的重复。
/// </summary>
public sealed class HttpProgramPackageSource : IPackageByteSource, IDisposable
{
    public const string DownloadPathFormat = "api/packages/{0}/download";

    private readonly Uri _baseAddress;
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public HttpProgramPackageSource(Uri baseAddress, string? deviceToken, HttpClient? httpClient = null)
    {
        _baseAddress = baseAddress ?? throw new ArgumentNullException(nameof(baseAddress));
        DeviceToken = deviceToken;
        _http = httpClient ?? new HttpClient();
        _ownsHttpClient = httpClient is null;
    }

    /// <summary>
    /// 设备令牌（D11）。可在实例上更新 —— 令牌轮换后不必重建下载器。
    /// 与 <see cref="ApiClient.DeviceToken"/> 同语义：没令牌就拒绝下载，而不是匿名发出去被 401。
    /// </summary>
    public string? DeviceToken { get; set; }

    /// <summary>拼下载地址：base 的路径前缀必须保留（<c>/club</c> + <c>api/...</c> → <c>/club/api/...</c>）。</summary>
    public static Uri BuildDownloadUri(Uri baseAddress, Guid packageId)
    {
        var baseText = baseAddress.ToString();
        if (!baseText.EndsWith('/'))
        {
            baseText += "/";
        }

        var relative = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            DownloadPathFormat,
            packageId.ToString("D"));

        return new Uri(new Uri(baseText), relative);
    }

    public async Task DownloadToAsync(
        PackageRef package,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(destination);

        var token = DeviceToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("没有设备令牌，不能下载包（先完成 enroll，D11）");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, BuildDownloadUri(_baseAddress, package.PackageId));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new PackageDownloadException(
                response.StatusCode,
                $"下载包 {package.PackageId} 失败：服务端返回 {(int)response.StatusCode} {response.StatusCode}");
        }

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await body.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }
}
