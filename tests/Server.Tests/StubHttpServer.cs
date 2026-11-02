using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ClubN1MM.Server.Tests;

/// <summary>stub 收到的一条请求（测试用来断言 <c>If-None-Match</c> 等头部真的发出去了）。</summary>
internal sealed record StubRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>stub 要回的一条响应。</summary>
internal sealed class StubResponse
{
    public int StatusCode { get; init; } = 200;

    public byte[] Body { get; init; } = Array.Empty<byte>();

    public string? ETag { get; init; }

    public bool IncludeContentLength { get; init; } = true;

    public static StubResponse Ok(byte[] body, string? etag = null) =>
        new() { StatusCode = 200, Body = body, ETag = etag };

    /// <summary>HTTP 304：按规范不含正文，也不带 Content-Length。</summary>
    public static StubResponse NotModified() =>
        new() { StatusCode = 304, IncludeContentLength = false };

    public static StubResponse Status(int statusCode) =>
        new() { StatusCode = statusCode, Body = Array.Empty<byte>() };
}

/// <summary>
/// 测试用的本地 stub HTTP 服务器：绑 <c>127.0.0.1:0</c>（系统分配随机端口），手写最小 HTTP/1.1 应答。
///
/// <para>为什么不用 <c>HttpListener</c>：本机 PowerShell 5.1（.NET Framework）里
/// <c>new HttpListener()</c> 直接抛 <c>PlatformNotSupportedException</c>（见 .scratch/evidence/T8.md
/// §环境探针），不确定 .NET 8 侧是否同样不可用；<c>TcpListener</c> 无平台依赖，且端口 0 天然没有
/// 「先探测空闲端口再占用」的竞态。仍然是**只在 127.0.0.1 上的本地 stub，不发任何外网请求**。</para>
/// </summary>
internal sealed class StubHttpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task _acceptLoop;
    private readonly Func<StubRequest, StubResponse> _handler;
    private readonly ConcurrentQueue<StubRequest> _requests = new();
    private int _disposed;

    private StubHttpServer(TcpListener listener, Func<StubRequest, StubResponse> handler)
    {
        _listener = listener;
        _handler = handler;

        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        BaseUrl = $"http://127.0.0.1:{port}";

        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cancellation.Token));
    }

    /// <summary>根地址，形如 <c>http://127.0.0.1:52341</c>。</summary>
    public string BaseUrl { get; }

    /// <summary>按到达顺序记录的请求（HttpClient 返回时请求一定已记录）。</summary>
    public IReadOnlyList<StubRequest> Requests => _requests.ToArray();

    public static StubHttpServer Start(Func<StubRequest, StubResponse> handler)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new StubHttpServer(listener, handler);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _cancellation.CancelAsync();
        _listener.Stop();

        try
        {
            await _acceptLoop;
        }
        catch
        {
            // accept 循环因 Stop/Cancel 退出属正常
        }

        _cancellation.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(client, cancellationToken), CancellationToken.None);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();

                var requestLine = await ReadLineAsync(stream, cancellationToken);
                if (string.IsNullOrEmpty(requestLine))
                {
                    return;
                }

                var parts = requestLine.Split(' ');
                var method = parts[0];
                var path = parts.Length > 1 ? parts[1] : "/";

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                while (true)
                {
                    var line = await ReadLineAsync(stream, cancellationToken);
                    if (string.IsNullOrEmpty(line))
                    {
                        break;
                    }

                    var separator = line.IndexOf(':');
                    if (separator > 0)
                    {
                        headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
                    }
                }

                var request = new StubRequest(method, path, headers);
                _requests.Enqueue(request);

                await WriteResponseAsync(stream, _handler(request), cancellationToken);
            }
            catch
            {
                // 单条连接出问题不掩盖测试结论
            }
        }
    }

    private static async Task WriteResponseAsync(NetworkStream stream, StubResponse response, CancellationToken cancellationToken)
    {
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(response.StatusCode).Append(' ').Append(ReasonPhrase(response.StatusCode)).Append("\r\n");
        head.Append("Content-Type: application/octet-stream\r\n");
        if (response.ETag is not null)
        {
            head.Append("ETag: ").Append(response.ETag).Append("\r\n");
        }

        if (response.IncludeContentLength)
        {
            head.Append("Content-Length: ").Append(response.Body.Length).Append("\r\n");
        }

        head.Append("Connection: close\r\n\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), cancellationToken);
        if (response.Body.Length > 0)
        {
            await stream.WriteAsync(response.Body, cancellationToken);
        }

        await stream.FlushAsync(cancellationToken);
    }

    private static string ReasonPhrase(int statusCode) => statusCode switch
    {
        200 => "OK",
        304 => "Not Modified",
        404 => "Not Found",
        _ => "Status",
    };

    private static async Task<string?> ReadLineAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var bytes = new List<byte>(64);
        var single = new byte[1];

        while (true)
        {
            var read = await stream.ReadAsync(single, cancellationToken);
            if (read == 0)
            {
                return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());
            }

            if (single[0] == (byte)'\n')
            {
                return Encoding.ASCII.GetString(bytes.ToArray()).TrimEnd('\r');
            }

            bytes.Add(single[0]);
            if (bytes.Count > 64 * 1024)
            {
                return null; // 防御：异常超长的请求行/头部
            }
        }
    }
}
