using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Storage;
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
    /// 下载一个<b>配置包</b>到 <paramref name="destinationPath"/>，并按 <paramref name="option"/> 声明的
    /// <c>sha256</c> 校验（C11 AC1 / C21）。
    ///
    /// <para><b>为什么期望值来自调用方递下来的 option，而不是本方法自己再拉一次 <c>/api/state</c></b>：
    /// C11 的原设计是"校验源只能是服务器当前状态"，代价是每个配置包下载都多一次状态往返 ——
    /// 配置缓存未命中时一个更新周期因此读 3 次状态（C21 票面的病）。C21 的解法<b>不是</b>退回
    /// "用调用方手里的 sha"（那正是 C11 特意否掉的过期快照），而是把"读 state"的责任上移到
    /// <b>已经读过 state 的调用方</b>：<c>ConfigDataSteps</c> 本周期只读一次 <c>/api/state</c> 并缓存，
    /// 于是这里收到的是<b>同一个对象里的</b> id 与声明 sha —— 不会出现"下 A 却按 B 的 sha 校验"这种
    /// 两个来源拼起来的组合。<b>"这个 option 确实出自本周期那次快照"是调用契约，类型系统不代劳</b>
    /// （<see cref="ConfigOption"/> 是公开 record，谁都能构造任意组合）；生产路径上它由唯一调用方
    /// <c>ConfigDataSteps.ApplyConfigAsync</c> 保证。校验源仍是"服务器声明的 sha256"，只是不再重复往返。</para>
    ///
    /// <para><b>本层的 fail-closed（三条，全部先于落盘）</b>：① 声明值形状非法 → <see cref="ApiException"/>、零 HTTP；
    /// ② 字节与声明不符 → <see cref="ConfigPackageChecksumException"/>，临时文件被删、目标路径不出现半个文件；
    /// ③ 服务端拒绝（未知包 404 / 已下架 / 无令牌 401）→ <see cref="ApiException"/>，同样不落盘。
    /// <b>本层不再自行判断"这个包是否在 <c>configs[]</c> 里"</b> —— 那需要一次状态往返，正是本票要消灭的；
    /// 该判定属于"已经读过 state 的那个调用方"（生产路径上 <c>ConfigDataSteps</c> 在调用本方法之前
    /// 就判成 <c>NotOffered</c>）。换句话说：<b>本层保证的是"落盘的字节一定与声明 sha 相符"，
    /// 不保证"这个包当前仍在售"</b>。</para>
    ///
    /// <para><b>不留半个文件</b>（AC6）：先写同目录 <c>&lt;dest&gt;.&lt;guid&gt;.part</c>，校验通过才
    /// <c>File.Move(overwrite:true)</c> 改名；任何失败都删掉临时文件再抛。
    /// 这里<b>不用</b> <c>File.Replace</c> —— 本机 Win32 <c>ReplaceFile</c> 被拒（AGENTS.md 硬事实 6）。</para>
    /// </summary>
    /// <exception cref="ConfigPackageChecksumException">字节与声明的 sha256 不符（文件已丢弃）。</exception>
    /// <exception cref="ApiException">非 2xx / 网络失败 / 声明的 sha256 形状非法。</exception>
    public async Task DownloadConfigPackageAsync(
        ConfigOption option,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var token = DeviceToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("没有设备令牌，不能下载配置包（先完成 enroll，D11）");
        }

        // ① 期望的 sha256 只认**服务器声明的那个值**（AC1）—— 调用方把它刚读到的那次 /api/state
        //    里的 configs[] 条目整份递下来（C21），本方法不再自己回查一次状态。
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
                option.PackageId.ToString("D")));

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
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                throw new ApiException(
                    HttpStatusCode.ServiceUnavailable,
                    string.Empty,
                    $"下载配置包 {option.PackageId} 失败：{ex.Message}",
                    ex);
            }

            using (response)
            {
                await CopyResponseBodyAsync(response, partialPath, $"下载配置包 {option.PackageId}", cancellationToken)
                    .ConfigureAwait(false);
            }

            // ③ 校验通过才让它出现在目标路径上（AC3：坏文件绝不交给合成器）
            var actual = Sha256Hex.OfFile(partialPath);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new ConfigPackageChecksumException(
                    expected,
                    actual,
                    $"配置包 {option.PackageId} 的 sha256 校验失败：期望 {expected}，实得 {actual}；已丢弃，未交给合成器");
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

    /// <summary>数据包的成员清单地址模板（C12 AC1）。</summary>
    public const string DataPackageFilesPathFormat = "api/packages/{0}/files";

    /// <summary>数据包某个成员的字节地址模板（C12 AC1）。</summary>
    public const string DataPackageFilePathFormat = "api/packages/{0}/files/{1}";

    /// <summary>
    /// 拉一个<b>数据包</b>的成员清单：<c>GET /api/packages/{id}/files</c>（C12 AC1）。
    ///
    /// <para>清单是<b>每个成员的 filename + sha256</b>（C1 把 <c>DataPackageRef.Files</c> 从
    /// <c>"&lt;filename&gt; &lt;sha256&gt;"</c> 收敛成结构化对象）。数据包没有单一包体，
    /// 逐个成员走 <see cref="DownloadPackageFileAsync"/>。</para>
    /// </summary>
    /// <exception cref="ApiException">非 2xx（未知包 404 / 无令牌 401）/ 网络失败 / JSON 不合法。</exception>
    public async Task<IReadOnlyList<PackageFileInfo>> GetDataPackageFilesAsync(
        Guid packageId,
        CancellationToken cancellationToken = default)
    {
        var token = DeviceToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("没有设备令牌，不能拉数据包清单（先完成 enroll，D11）");
        }

        var uri = BuildEndpoint(string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            DataPackageFilesPathFormat,
            packageId.ToString("D")));

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var body = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        return Deserialize<PackageFileInfo[]>(body);
    }

    /// <summary>
    /// 下载数据包里的一个成员到 <paramref name="destinationPath"/>，并按 <paramref name="sha256"/> 校验（C12 AC1）。
    ///
    /// <para>期望值由**调用方**给（清单里的 sha256），而不是像配置包那样回查 <c>/api/state</c>：
    /// 数据包的每个成员各有自己的 sha，清单就是权威。</para>
    ///
    /// <para><b>不留半个文件</b>（AC6）：先写同目录 <c>&lt;dest&gt;.&lt;guid&gt;.part</c>，校验通过才
    /// <c>File.Move(overwrite:true)</c> 改名；任何失败都删掉临时文件再抛。不用 <c>File.Replace</c>
    /// —— 本机 <c>ReplaceFile</c> 被拒（AGENTS.md 硬事实 6）。</para>
    /// </summary>
    /// <exception cref="DataPackageChecksumException">字节与声明的 sha256 不符（文件已丢弃）。</exception>
    /// <exception cref="ApiException">非 2xx / 网络失败 / 形状非法的 sha256。</exception>
    public async Task DownloadPackageFileAsync(
        Guid packageId,
        string sha256,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var token = DeviceToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("没有设备令牌，不能下载数据包成员（先完成 enroll，D11）");
        }

        // ① 形状先判：sha256 会被拼进 URL 路径。含 '/' 或 '..' 就能改写请求目标（路径穿越），
        //    而且服务端按 Ordinal 匹配小写规范形式（C1），大写同值本来就会 404 —— 先拒绝，别发出去。
        if (!Sha256Hex.IsWellFormed(sha256))
        {
            throw new ApiException(
                HttpStatusCode.OK,
                string.Empty,
                $"数据包成员的 sha256 不是 64 位十六进制：{sha256 ?? "<null>"}；拒绝下载");
        }

        var expected = Sha256Hex.Normalize(sha256);

        // ② 临时名每次唯一：托盘常驻与用户手动可能同时触发落地，固定名会互踩出半份内容（AC6）
        var partialPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            var uri = BuildEndpoint(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                DataPackageFilePathFormat,
                packageId.ToString("D"),
                expected));

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            HttpResponseMessage response;
            try
            {
                // ResponseHeadersRead：正文边收边写盘，不把整个成员读进内存
                response = await _http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                throw new ApiException(
                    HttpStatusCode.ServiceUnavailable,
                    string.Empty,
                    $"下载数据包 {packageId} 的成员 {expected} 失败：{ex.Message}",
                    ex);
            }

            using (response)
            {
                await CopyResponseBodyAsync(response, partialPath, $"下载数据包 {packageId} 的成员 {expected}", cancellationToken)
                    .ConfigureAwait(false);
            }

            // ③ 校验通过才让它出现在目标路径上（AC4：坏字节绝不落到落点目录）
            var actual = Sha256Hex.OfFile(partialPath);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new DataPackageChecksumException(
                    expected,
                    actual,
                    $"数据包 {packageId} 的成员 {expected} 校验失败：期望 {expected}，实得 {actual}；已丢弃");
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

    /// <summary>
    /// **收完响应头之后**的相位：非 2xx 读错误正文、否则把正文流式写进 <paramref name="partialPath"/>。
    ///
    /// <para><b>C20 / D6</b>：这个相位原先**没有任何 catch** —— 而 <c>HttpClient.Timeout</c> 到点、或连接
    /// 在正文中途断掉时，这里抛的是 <see cref="TaskCanceledException"/>（<see cref="OperationCanceledException"/>
    /// 的子类）。它于是裸奔穿出下载方法：既违反"永不抛应用失败式异常"，也让上层（配置/数据落地）**看不见**
    /// 这次失败、不走自己的清理路径，落点目录里留下暂存垃圾。这里用与"收响应头"相位**同一对** catch
    /// 把它归一成 <see cref="ApiException"/>；**调用方令牌**导致的取消照旧原样上抛（关窗/退出不是下载失败）。</para>
    /// </summary>
    /// <param name="response">已收完响应头的响应（生命周期归调用方，本方法不释放）。</param>
    /// <param name="partialPath">正文落地的中途文件（调用方负责清理）。</param>
    /// <param name="bodyContext">失败消息的前缀，例如"下载配置包 {id}"。</param>
    /// <param name="cancellationToken">调用方的令牌。</param>
    private static async Task CopyResponseBodyAsync(
        HttpResponseMessage response,
        string partialPath,
        string bodyContext,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new ApiException(
                    response.StatusCode,
                    body,
                    $"{bodyContext} 失败：服务端返回 {(int)response.StatusCode} {response.StatusCode}：{Truncate(body)}");
            }

            await using var source = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var destination = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 调用方主动取消（关窗/退出）不是"服务端不可用"，原样上抛让上层安静收尾
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // 走到这里的是网络失败或 HttpClient.Timeout 触发的取消（调用方令牌没取消）
            throw new ApiException(
                HttpStatusCode.ServiceUnavailable,
                string.Empty,
                $"{bodyContext} 失败：{ex.Message}",
                ex);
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
        // 用 OperationCanceledException（TaskCanceledException 的基类）而不是收窄到子类：
        // 这个方法被 ResponseContentRead 调用（正文读取在**它内部**完成），所以它同时罩着"正文/字符串读取"
        // 相位 —— 只包 TaskCanceledException 会把非调用方原因的那一类取消漏在外面（C20 / D6）。
        // 调用方令牌取消由上面那条 filter 先接住、原样上抛。
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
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
    /// <summary>
    /// 删除下载中途文件；不存在也算成功。
    ///
    /// <para>C20 / D3：清理实现已抽到 <see cref="AtomicReplace.TryDeleteFile"/> —— 那里会先清只读属性再删
    /// （<c>File.Copy</c> 会让文件继承目标属性）。本类原先那份**没有**这一步，是更弱的一份拷贝；
    /// 留着它就等于"清理助手仍有两处、其中一处还会删不掉只读残留"。</para>
    /// </summary>
    private static void TryDeleteFile(string path) => AtomicReplace.TryDeleteFile(path);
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

/// <summary>
/// 下载到的数据包<b>成员</b>字节与清单里声明的 sha256 不符（C12 AC1/AC4）。
///
/// <para>与 <see cref="ConfigPackageChecksumException"/> 分开：配置包的期望值来自 <c>/api/state</c>，
/// 成员的期望值来自清单；两者是不同的契约，合成一个类型会让"该去查哪里"这件事变模糊。
/// 文件此刻<b>已被丢弃</b>，异常只负责把期望值/实测值带出来。</para>
/// </summary>
public sealed class DataPackageChecksumException : Exception
{
    public DataPackageChecksumException(string expectedSha256, string actualSha256, string message)
        : base(message)
    {
        ExpectedSha256 = expectedSha256;
        ActualSha256 = actualSha256;
    }

    /// <summary>清单里声明的 sha256（规范化小写）。</summary>
    public string ExpectedSha256 { get; }

    /// <summary>实测到的 sha256。</summary>
    public string ActualSha256 { get; }
}
