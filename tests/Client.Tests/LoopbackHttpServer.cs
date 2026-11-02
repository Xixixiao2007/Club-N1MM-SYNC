using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ClubN1MM.Client.Tests;

/// <summary>loopback 服务器收到的一条请求（供断言客户端真的发了什么）。</summary>
public sealed record RecordedRequest(
    string Method,
    string Target,
    IReadOnlyDictionary<string, string> Headers,
    string Body)
{
    public string? Header(string name)
        => Headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>loopback 服务器要回的一条响应。</summary>
public sealed record CannedResponse(int StatusCode, string Json)
{
    public static CannedResponse Ok(string json) => new(200, json);

    public static CannedResponse Status(int statusCode, string json) => new(statusCode, json);
}

/// <summary>
/// 极小的 **真 HTTP/1.1 回环服务器**：TcpListener + 手写报文，跑在 127.0.0.1 的随机端口上。
///
/// 为什么不用 <c>HttpListener</c>：http.sys 需要 URL ACL 预留，非管理员常常直接
/// <c>HttpListenerException 5</c>；为什么不用 `ServerApp` 起真 Kestrel：
/// 那会把本工程绑到 T9 正在改的 <c>src/Server</c> 上（并发写冲突，见 .scratch/plans/T3.md §2）。
///
/// 因此 AC5 是**真的走 TCP + 真 HTTP 报文 + 真 HttpClient**，只是"对端"由测试自己扮演；
/// 返回体的**字段形状**由 <c>src/Shared/Contracts.cs</c> + <c>ClubJson</c> 决定，
/// 并由 <c>StateApiTests.Fixture_matches_shared_contract_serialization</c> 反向校验，避免 fixture 写歪。
/// </summary>
public sealed class LoopbackHttpServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Func<RecordedRequest, CannedResponse> _responder;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly List<RecordedRequest> _requests = new();
    private readonly object _gate = new();

    public LoopbackHttpServer(Func<RecordedRequest, CannedResponse> responder)
    {
        _responder = responder;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        BaseAddress = new Uri($"http://127.0.0.1:{port}");
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public Uri BaseAddress { get; }

    /// <summary>已收到的全部请求（按到达顺序）。</summary>
    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return _requests.ToArray();
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _listener.Stop();
        }
        catch
        {
            // 关闭期竞态不重要
        }

        try
        {
            _acceptLoop.Wait(TimeSpan.FromSeconds(5));
        }
        catch
        {
            // 同上
        }

        _cts.Dispose();
        _listener.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                return; // 监听器已停
            }

            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();

                var (head, leftover) = await ReadHeadAsync(stream);
                if (head is null)
                {
                    return;
                }

                var (method, target, headers) = ParseHead(head);

                var length = 0;
                if (headers.TryGetValue("content-length", out var rawLength)
                    && int.TryParse(rawLength, out var parsed))
                {
                    length = parsed;
                }

                // 头部与 body 常在同一次 TCP 读里到达：先用 leftover，再继续读剩下的
                var body = length > 0
                    ? await ReadExactlyAsync(stream, length, leftover)
                    : Array.Empty<byte>();

                var recorded = new RecordedRequest(
                    method,
                    target,
                    headers,
                    Encoding.UTF8.GetString(body));

                lock (_gate)
                {
                    _requests.Add(recorded);
                }

                var response = _responder(recorded);
                await WriteResponseAsync(stream, response);
            }
            catch
            {
                // 测试断言会在 Requests 上失败；这里不吞成假绿
            }
        }
    }

    private static async Task<(byte[]? Head, byte[] Leftover)> ReadHeadAsync(NetworkStream stream)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[1024];

        while (true)
        {
            var read = await stream.ReadAsync(chunk);
            if (read <= 0)
            {
                return (null, Array.Empty<byte>());
            }

            buffer.Write(chunk, 0, read);
            var bytes = buffer.GetBuffer();
            var length = (int)buffer.Length;
            for (var i = 3; i < length; i++)
            {
                if (bytes[i - 3] == (byte)'\r' && bytes[i - 2] == (byte)'\n'
                    && bytes[i - 1] == (byte)'\r' && bytes[i] == (byte)'\n')
                {
                    var headEnd = i - 3;          // "\r\n\r\n" 的起点
                    var bodyStart = i + 1;        // 跳过 4 字节分隔符
                    var head = bytes.AsSpan(0, headEnd).ToArray();
                    var leftover = bodyStart < length
                        ? bytes.AsSpan(bodyStart, length - bodyStart).ToArray()
                        : Array.Empty<byte>();
                    return (head, leftover);
                }
            }

            if (length > 64 * 1024)
            {
                return (null, Array.Empty<byte>());
            }
        }
    }

    private static (string Method, string Target, Dictionary<string, string> Headers) ParseHead(byte[] head)
    {
        var text = Encoding.UTF8.GetString(head);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        var requestLine = lines[0].Split(' ');
        var method = requestLine[0];
        var target = requestLine.Length > 1 ? requestLine[1] : "/";

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        return (method, target, headers);
    }

    private static async Task<byte[]> ReadExactlyAsync(NetworkStream stream, int count, byte[] alreadyRead)
    {
        var data = new byte[count];
        var offset = 0;

        if (alreadyRead.Length > 0)
        {
            offset = Math.Min(alreadyRead.Length, count);
            Array.Copy(alreadyRead, data, offset);
        }

        while (offset < count)
        {
            var read = await stream.ReadAsync(data.AsMemory(offset, count - offset));
            if (read <= 0)
            {
                break;
            }

            offset += read;
        }

        return offset == count ? data : data[..offset];
    }

    private static async Task WriteResponseAsync(NetworkStream stream, CannedResponse response)
    {
        var body = Encoding.UTF8.GetBytes(response.Json);
        var head =
            $"HTTP/1.1 {response.StatusCode} {ReasonPhrase(response.StatusCode)}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Connection: close\r\n" +
            "\r\n";

        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private static string ReasonPhrase(int status) => status switch
    {
        200 => "OK",
        401 => "Unauthorized",
        403 => "Forbidden",
        409 => "Conflict",
        _ => "Status",
    };
}
