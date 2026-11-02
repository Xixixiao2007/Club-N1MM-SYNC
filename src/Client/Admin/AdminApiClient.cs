using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClubN1MM.Client.Api;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Admin;

/// <summary>
/// 管理动作的 HTTP 封装（SPEC §4 的 <c>/api/admin/**</c> 面）。
///
/// 与 <see cref="ApiClient"/>（成员侧的 enroll / state）并列而不是合并：
/// 那边的三个不变量（ClubJson 唯一出处、Bearer 令牌、非 2xx 抛异常）本类照样遵守，
/// 但管理面是"管理员在客户端内点按钮"的入口，先独立成类，等 T4/T5 需要时再抽公共传输。
///
/// 权限不在这里判（D3）：本类只是把请求发出去，403 由服务端返回并原样抛
/// <see cref="ApiException"/> —— 客户端隐藏按钮**不等于**权限，只是减少误点。
/// </summary>
public sealed class AdminApiClient : IDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly Uri _baseAddress;

    public AdminApiClient(Uri baseAddress, string deviceToken, HttpClient? httpClient = null, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceToken);

        if (!baseAddress.IsAbsoluteUri || (baseAddress.Scheme != Uri.UriSchemeHttp && baseAddress.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"服务器地址必须是绝对的 http/https 地址，实得：{baseAddress}", nameof(baseAddress));
        }

        _baseAddress = baseAddress;
        DeviceToken = deviceToken;

        if (httpClient is null)
        {
            _http = new HttpClient { Timeout = timeout ?? DefaultTimeout };
            _ownsHttpClient = true;
        }
        else
        {
            _http = httpClient;
            _ownsHttpClient = false;
        }
    }

    /// <summary>设备令牌（D11）。管理动作全部靠它，服务端按它判角色。</summary>
    public string DeviceToken { get; }

    // ---- 包：上传 / 列表 / 发布 / 撤回 / 切推荐版 ----

    public async Task<UploadResponse> UploadPackageAsync(
        PackageKind kind,
        string version,
        string filePath,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        await using var stream = File.OpenRead(filePath);
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(KindToWire(kind), Encoding.UTF8), "kind");
        form.Add(new StringContent(version, Encoding.UTF8), "version");
        form.Add(new StringContent(notes ?? string.Empty, Encoding.UTF8), "notes");

        var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", Path.GetFileName(filePath));

        using var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint("api/packages")) { Content = form };
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<UploadResponse>(body);
    }

    public async Task<IReadOnlyList<AdminPackage>> ListPackagesAsync(
        PackageKind? kind = null,
        CancellationToken cancellationToken = default)
    {
        var path = kind is null
            ? "api/admin/packages"
            : $"api/admin/packages?kind={KindToWire(kind.Value)}";

        using var request = new HttpRequestMessage(HttpMethod.Get, BuildEndpoint(path));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<List<AdminPackage>>(body);
    }

    public Task<PackageStateResponse> PublishAsync(Guid packageId, CancellationToken cancellationToken = default) =>
        ChangePackageStateAsync(packageId, PackageState.Published, cancellationToken);

    public Task<PackageStateResponse> ArchiveAsync(Guid packageId, CancellationToken cancellationToken = default) =>
        ChangePackageStateAsync(packageId, PackageState.Archived, cancellationToken);

    private async Task<PackageStateResponse> ChangePackageStateAsync(
        Guid packageId,
        PackageState state,
        CancellationToken cancellationToken)
    {
        using var request = JsonPost(
            $"api/admin/packages/{packageId:D}/state",
            new PackageStateRequest(state));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<PackageStateResponse>(body);
    }

    /// <summary>切推荐版。program / data 各一个指针；config 没有单一指针（D6），服务端会拒 400。</summary>
    public async Task<AdminPinResult> PinAsync(
        PackageKind kind,
        Guid packageId,
        CancellationToken cancellationToken = default)
    {
        using var request = JsonPost("api/admin/pin", new PinRequest(kind, packageId));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<AdminPinResult>(body);
    }

    // ---- 设备：列表 / 撤销 ----

    public async Task<IReadOnlyList<AdminDevice>> ListDevicesAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildEndpoint("api/admin/devices"));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<List<AdminDevice>>(body);
    }

    public async Task<AdminDeviceRevoke> RevokeDeviceAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, BuildEndpoint($"api/admin/devices/{deviceId:D}"));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<AdminDeviceRevoke>(body);
    }

    // ---- 邀请码 ----

    public async Task<InviteResponse> CreateInviteAsync(
        DeviceRole role,
        bool canUpload,
        int ttlMinutes = 60,
        CancellationToken cancellationToken = default)
    {
        using var request = JsonPost("api/admin/invites", new InviteRequest(role, canUpload, ttlMinutes));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<InviteResponse>(body);
    }

    // ---- 设置与冻结 ----

    public async Task<SettingsResponse> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildEndpoint("api/admin/settings"));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<SettingsResponse>(body);
    }

    public async Task<SettingsResponse> UpdateSettingsAsync(
        bool? uploadsEnabled,
        bool? weekendFreezeEnabled,
        CancellationToken cancellationToken = default)
    {
        using var request = JsonPost("api/admin/settings", new SettingsRequest(uploadsEnabled, weekendFreezeEnabled));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<SettingsResponse>(body);
    }

    public async Task<AdminFreezeWindows> GetFreezeAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildEndpoint("api/admin/freeze"));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<AdminFreezeWindows>(body);
    }

    /// <summary>整体替换冻结窗口（传空集合即清空）。</summary>
    public async Task<AdminFreezeWindows> SetFreezeAsync(
        IReadOnlyList<AdminFreezeWindow> windows,
        CancellationToken cancellationToken = default)
    {
        using var request = JsonPost("api/admin/freeze", new AdminFreezeWindowsRequest(windows));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<AdminFreezeWindows>(body);
    }

    // ---- 审计 ----

    public async Task<IReadOnlyList<AuditItem>> ListAuditAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildEndpoint($"api/admin/audit?limit={limit}"));
        var body = await SendAsync(request, cancellationToken);
        return Deserialize<List<AuditItem>>(body);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    // ---- 内部 ----

    private static string KindToWire(PackageKind kind) => kind switch
    {
        PackageKind.Data => "data",
        PackageKind.Config => "config",
        _ => "program",
    };

    private HttpRequestMessage JsonPost<T>(string path, T payload)
    {
        var json = JsonSerializer.Serialize(payload, ClubJson.Options);
        return new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(path))
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private Uri BuildEndpoint(string relativePath)
    {
        // 同 ApiClient：保留 base 的路径前缀（部署者可能把服务挂在 /club 下，D5）
        var baseText = _baseAddress.ToString();
        if (!baseText.EndsWith('/'))
        {
            baseText += "/";
        }

        return new Uri(new Uri(baseText), relativePath);
    }

    private async Task<string> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", DeviceToken);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ApiException(
                HttpStatusCode.ServiceUnavailable,
                string.Empty,
                $"请求 {request.Method} {request.RequestUri} 失败：{ex.Message}",
                ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new ApiException(
                    response.StatusCode,
                    body,
                    $"服务端返回 {(int)response.StatusCode} {response.StatusCode}：{Truncate(body)}");
            }

            return body;
        }
    }

    private static T Deserialize<T>(string body)
    {
        try
        {
            var value = JsonSerializer.Deserialize<T>(body, ClubJson.Options);
            if (value is null)
            {
                throw new ApiException(HttpStatusCode.OK, body, "服务端返回了 null 正文（期望 JSON）");
            }

            return value;
        }
        catch (JsonException ex)
        {
            throw new ApiException(
                HttpStatusCode.OK,
                body,
                $"服务端返回的 JSON 无法反序列化为 {typeof(T).Name}：{ex.Message}",
                ex);
        }
    }

    private static string Truncate(string text, int max = 300)
        => text.Length <= max ? text : text[..max] + "…";
}
