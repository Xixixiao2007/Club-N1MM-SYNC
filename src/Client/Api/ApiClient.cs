using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClubN1MM.Client.Installer;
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

    /// <summary>配置包的下载地址模板（C11 AC1）。</summary>
    public const string ConfigDownloadPathFormat = "api/packages/{0}/download";

    /// <summary>
    /// 下载一个<b>配置包</b>到 <paramref name="destinationPath"/>，并按 <c>/api/state</c> 里
    /// <c>configs[].sha256</c> 校验（C11 AC1）。
    ///
    /// <para><b>为什么期望值来自 <c>/api/state</c> 而不是调用方参数</b>：票面给的签名只有
    /// <c>(packageId, destinationPath, ct)</c>，而 AC1 明写"下载完成后按 <c>/state.configs[].sha256</c> 校验" ——
    /// 于是校验源只能是服务器当前状态，而不是一个可能过期的本地副本。
    /// 副作用是"配置包已不在服务器配置列表里"也会被自然挡在门外（fail-closed）。</para>
    ///
    /// <para><b>不留半个文件</b>（AC6）：先写同目录 <c>&lt;dest&gt;.&lt;guid&gt;.part</c>，校验通过才
    /// <c>File.Move(overwrite:true)</c> 改名；任何失败都删掉临时文件再抛。
    /// 这里<b>不用</b> <c>File.Replace</c> —— 本机 Win32 <c>ReplaceFile</c> 被拒（AGENTS.md 硬事实 6）。</para>
    /// </summary>
    /// <exception cref="ConfigPackageChecksumException">字节与声明的 sha256 不符（文件已丢弃）。</exception>
    /// <exception cref="ApiException">非 2xx / 网络失败 / 配置包不在 <c>configs[]</c> 里。</exception>
    public async Task DownloadConfigPackageAsync(
        Guid packageId,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var token = DeviceToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("没有设备令牌，不能下载配置包（先完成 enroll，D11）");
        }

        // ① 期望的 sha256 只认服务器**当前**状态（AC1），不认调用方传进来的值
        var state = await GetStateAsync(cancellationToken).ConfigureAwait(false);
        var option = state.Configs.FirstOrDefault(item => item.PackageId == packageId);
        if (option is null)
        {
            throw new ApiException(
                HttpStatusCode.NotFound,
                string.Empty,
                $"配置包 {packageId} 不在 /api/state 的 configs[] 里：拒绝下载（不做无校验的落盘）");
        }

        if (!Sha256Hex.IsWellFormed(option.Sha256))
        {
            throw new ApiException(
                HttpStatusCode.OK,
                string.Empty,
                $"服务器下发的配置包 sha256 不是 64 位十六进制：{option.Sha256 ?? "<null>"}；拒绝下载");
        }

        var expected = Sha256Hex.Normalize(option.Sha256);

        // ② 临时名每次唯一：托盘常驻与用户手动可能同时切换配置，固定名会互踩出半份内容（AC6）
        var partialPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            var uri = BuildEndpoint(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                ConfigDownloadPathFormat,
                packageId.ToString("D")));

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            HttpResponseMessage response;
            try
            {
                // ResponseHeadersRead：正文边收边写盘，不把整包读进内存（AC1 的「流式」）
                response = await _http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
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
                    $"下载配置包 {packageId} 失败：{ex.Message}",
                    ex);
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    throw new ApiException(
                        response.StatusCode,
                        body,
                        $"下载配置包 {packageId} 失败：服务端返回 {(int)response.StatusCode} {response.StatusCode}：{Truncate(body)}");
                }

                await using var source = await response.Content
                    .ReadAsStreamAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using var destination = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
            }

            // ③ 校验通过才让它出现在目标路径上（AC3：坏文件绝不交给合成器）
            var actual = Sha256Hex.OfFile(partialPath);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new ConfigPackageChecksumException(
                    expected,
                    actual,
                    $"配置包 {packageId} 的 sha256 校验失败：期望 {expected}，实得 {actual}；已丢弃，未交给合成器");
            }

            File.Move(partialPath, destinationPath, overwrite: true);
        }
        catch
        {
            // 任何失败都清掉临时文件：失败路径不留半个文件（AC6）
            TryDeleteFile(partialPath);
            throw;
        }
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

    /// <summary>删除临时文件；不存在也算成功，失败不掩盖原始异常。</summary>
    private static void TryDeleteFile(string path)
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
            // 清理尽力而为
        }
    }
}

/// <summary>
/// 下载到的配置包字节与 <c>/api/state</c> 里 <c>configs[].sha256</c> 不符（C11 AC3）。
///
/// <para>单独成一个异常类型而不是复用 <see cref="ApiException"/>：服务层必须把"坏字节"映射成
/// <c>FailedChecksum</c>、把"下载失败"映射成 <c>FailedDownload</c> —— 票面里这是两个结局，
/// 靠状态码猜是猜不准的。文件此刻<b>已被丢弃</b>，异常只负责把期望值/实测值带出来。</para>
/// </summary>
public sealed class ConfigPackageChecksumException : Exception
{
    public ConfigPackageChecksumException(string expectedSha256, string actualSha256, string message)
        : base(message)
    {
        ExpectedSha256 = expectedSha256;
        ActualSha256 = actualSha256;
    }

    /// <summary>服务器声明的 sha256（规范化小写）。</summary>
    public string ExpectedSha256 { get; }

    /// <summary>实测到的 sha256。</summary>
    public string ActualSha256 { get; }
}
