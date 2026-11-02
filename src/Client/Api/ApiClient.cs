using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Api;

/// <summary>
/// 服务端 HTTP 客户端：<c>POST /api/enroll</c>、<c>GET /api/state</c>（SPEC §4）。
///
/// 三件事只在这里做一次，别处不重复：
/// ① 序列化/反序列化统一走 <see cref="ClubJson.Options"/>（蛇形字段 + camelCase 枚举的唯一出处）；
/// ② 设备令牌统一挂 <c>Authorization: Bearer</c>（D11：此后所有请求静默带令牌）；
/// ③ 非 2xx 一律抛 <see cref="ApiException"/>，不静默降级。
/// </summary>
public sealed class ApiClient : IDisposable
{
    /// <summary>
    /// 默认超时。SPEC §5.4 的「2 秒」是**定时更新检查**的预算（T4/T5 传自己的值），
    /// 而 enroll 是人手动点击、可能跨公网的一次性动作，用 2 秒会把慢网环境下的人卡死。
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly Uri _baseAddress;

    public ApiClient(Uri baseAddress, string? deviceToken = null, HttpClient? httpClient = null, TimeSpan? timeout = null)
    {
        if (baseAddress is null)
        {
            throw new ArgumentException("服务器地址不能为空", nameof(baseAddress));
        }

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
            // 外部注入的 HttpClient 不归本类处置（也不改它的 Timeout）
            _http = httpClient;
            _ownsHttpClient = false;
        }
    }

    /// <summary>设备令牌（D11）。为 null 时拒绝发需要认证的请求，而不是匿名发出去被 401。</summary>
    public string? DeviceToken { get; set; }

    /// <summary>把用户填的服务器地址规范化成绝对 http/https URI。非法即抛，不猜。 </summary>
    public static Uri ParseBaseAddress(string? serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            throw new ArgumentException("服务器地址不能为空", nameof(serverUrl));
        }

        var trimmed = serverUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException($"服务器地址不是合法的绝对地址：{trimmed}", nameof(serverUrl));
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"服务器地址必须是 http/https，实得：{uri.Scheme}", nameof(serverUrl));
        }

        return uri;
    }

    /// <summary>首次运行的换码：邀请码 → 长期设备令牌（SPEC §5.2 第 1 步）。</summary>
    public async Task<EnrollResponse> EnrollAsync(
        string inviteCode,
        string machineName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(machineName);

        var payload = JsonSerializer.Serialize(
            new EnrollRequest(inviteCode, machineName),
            ClubJson.Options);

        using var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint("api/enroll"))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };

        var body = await SendAsync(request, cancellationToken);
        return Deserialize<EnrollResponse>(body);
    }

    /// <summary>拉当前组合状态（SPEC §3.2 / AC5）。</summary>
    public async Task<CompositionState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var token = DeviceToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("没有设备令牌，不能拉 /api/state（先完成 enroll，D11）");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, BuildEndpoint("api/state"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var body = await SendAsync(request, cancellationToken);
        return Deserialize<CompositionState>(body);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    private Uri BuildEndpoint(string relativePath)
    {
        // base 的路径前缀要保留（部署者可能把服务挂在 /club 下，D5），
        // 因此先补成目录形式再拼相对路径 —— 否则 "/club" + "api/state" 会被解析到根。
        var baseText = _baseAddress.ToString();
        if (!baseText.EndsWith('/'))
        {
            baseText += "/";
        }

        return new Uri(new Uri(baseText), relativePath);
    }

    private async Task<string> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 调用方主动取消（关窗/退出）不是"服务端不可用"，原样上抛让上层安静收尾
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // 走到这里的是网络失败或 HttpClient.Timeout 触发的取消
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
                throw new ApiException(
                    HttpStatusCode.OK,
                    body,
                    "服务端返回了 null 正文（期望 JSON 对象）");
            }

            return value;
        }
        catch (JsonException ex)
        {
            // 解析失败必须响亮：静默返回空状态会让"没检查"看起来像"已是最新"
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
