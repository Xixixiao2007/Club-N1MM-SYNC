using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClubN1MM.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace ClubN1MM.Server.Tests;

/// <summary>
/// 集成测试底座：每个实例一套独立临时数据目录 + 进程内启动的真 Kestrel（动态端口）。
/// 用真 HTTP 而不是 Mvc.Testing（后者所需的 NuGet 包在本机离线不可得，见 .scratch/plans/T2.md §0）。
/// 同时捕获控制台输出，供 AC1「首次启动打印管理员邀请码」断言。
/// </summary>
internal sealed class ServerHarness : IAsyncDisposable
{
    private static readonly Regex AdminCodePattern =
        new(@"管理员邀请码[^\r\n]*?[:：]\s*(?<code>[A-Za-z0-9_\-]+)", RegexOptions.Compiled);

    private readonly WebApplication _app;
    private readonly StringBuilder _captured;
    private readonly object _consoleGate;
    private readonly TextWriter _originalOut;

    private ServerHarness(
        WebApplication app,
        HttpClient client,
        string dataDir,
        StringBuilder captured,
        object consoleGate,
        TextWriter originalOut)
    {
        _app = app;
        Client = client;
        DataDir = dataDir;
        _captured = captured;
        _consoleGate = consoleGate;
        _originalOut = originalOut;
    }

    public HttpClient Client { get; }

    public string DataDir { get; }

    /// <summary>
    /// 服务容器。T11 用它机械核对「服务真的注册进 DI 了」（AC1），
    /// 而不是只证明"某处能 new 出来"。
    /// </summary>
    public IServiceProvider Services => _app.Services;

    /// <summary>截至目前服务端的控制台输出（含框架日志）。Kestrel 会在别的线程上写日志，故加锁。</summary>
    public string ConsoleText
    {
        get
        {
            lock (_consoleGate)
            {
                return _captured.ToString();
            }
        }
    }

    /// <summary>从控制台输出里解析出的管理员邀请码；未打印则抛错（这就是 AC1 的断言点）。</summary>
    public string AdminInviteCode
    {
        get
        {
            var match = AdminCodePattern.Match(ConsoleText);
            if (!match.Success)
            {
                throw new AssertFailedException(
                    "首次启动未在控制台打印管理员邀请码（AC1）。控制台实际输出：\n" + ConsoleText);
            }

            return match.Groups["code"].Value;
        }
    }

    /// <summary>
    /// 启动一个进程内服务端。
    /// <paramref name="configure"/> 在 <see cref="ServerApp.Build"/> 装配**之前**执行，
    /// 供测试替换/追加服务（T11 用它注入 stub <see cref="HttpClient"/>）。
    /// <paramref name="extraArgs"/> 原样追加到启动参数：需要影响 <see cref="ServerOptions"/>
    /// 的配置（如数据源 URL）走这里，而不是 configure —— 组合根的读取顺序不因测试而改。
    /// </summary>
    public static async Task<ServerHarness> StartAsync(
        string? adminInviteCode = null,
        Action<WebApplicationBuilder>? configure = null,
        params string[] extraArgs)
    {
        var dataDir = Path.Combine(Path.GetTempPath(), "clubn1mm-t2-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dataDir);

        var captured = new StringBuilder();
        var consoleGate = new object();
        var originalOut = Console.Out;
        Console.SetOut(new TeeWriter(originalOut, captured, consoleGate));

        var args = new List<string>
        {
            "--urls", "http://127.0.0.1:0",
            "--data-dir", dataDir,
        };
        if (adminInviteCode is not null)
        {
            args.Add("--admin-invite-code");
            args.Add(adminInviteCode);
        }

        args.AddRange(extraArgs);

        WebApplication? app = null;
        try
        {
            app = ServerApp.Build(args.ToArray(), configure);
            await app.StartAsync();

            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            var baseUrl = addresses?.Addresses.FirstOrDefault()
                          ?? throw new InvalidOperationException("Kestrel 未暴露监听地址");

            var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
            return new ServerHarness(app, client, dataDir, captured, consoleGate, originalOut);
        }
        catch
        {
            Console.SetOut(originalOut);
            if (app is not null)
            {
                await app.DisposeAsync();
            }

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _app.StopAsync(timeout.Token);
        }
        catch
        {
            // 关闭失败不应掩盖测试结论
        }

        await _app.DisposeAsync();
        Console.SetOut(_originalOut);

        try
        {
            Directory.Delete(DataDir, recursive: true);
        }
        catch
        {
            // 临时目录清理失败不影响判定
        }
    }

    // ---- API 便捷方法：让每条 AC 的测试都读起来就是那条 AC ----

    public HttpRequestMessage NewRequest(HttpMethod method, string path, string? token)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    public async Task<HttpResponseMessage> PostJsonAsync<T>(string path, T body, string? token)
    {
        var request = NewRequest(HttpMethod.Post, path, token);
        request.Content = JsonContent.Create(body, options: ClubJson.Options);
        return await Client.SendAsync(request);
    }

    public async Task<HttpResponseMessage> GetAsync(string path, string? token) =>
        await Client.SendAsync(NewRequest(HttpMethod.Get, path, token));

    public async Task<HttpResponseMessage> UploadPackageAsync(
        string token,
        string kind,
        string version,
        byte[] content,
        string filename = "N1MMInstaller.exe",
        string notes = "")
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(kind, Encoding.UTF8), "kind");
        form.Add(new StringContent(version, Encoding.UTF8), "version");
        form.Add(new StringContent(notes, Encoding.UTF8), "notes");

        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", filename);

        var request = NewRequest(HttpMethod.Post, "/api/packages", token);
        request.Content = form;
        return await Client.SendAsync(request);
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var value = await response.Content.ReadFromJsonAsync<T>(ClubJson.Options);
        Assert.IsNotNull(value, $"响应体无法反序列化成 {typeof(T).Name}");
        return value!;
    }

    /// <summary>用首次启动打印的管理员邀请码换到管理员身份（AC2）。</summary>
    public async Task<EnrollResponse> EnrollAdminAsync(string machineName = "admin-pc")
    {
        var response = await PostJsonAsync(
            "/api/enroll",
            new EnrollRequest(AdminInviteCode, machineName),
            token: null);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, "管理员邀请码应当可直接加入");
        var enrolled = await ReadAsync<EnrollResponse>(response);
        Assert.AreEqual(DeviceRole.Admin, enrolled.Role);
        return enrolled;
    }

    /// <summary>管理员签发一张邀请码；返回明文码。</summary>
    public async Task<string> CreateInviteAsync(
        string adminToken,
        DeviceRole role = DeviceRole.Member,
        bool canUpload = false,
        int ttlMinutes = 60)
    {
        var response = await PostJsonAsync(
            "/api/admin/invites",
            new InviteRequest(role, canUpload, ttlMinutes),
            adminToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, "管理员应当能签发邀请码");
        var invite = await ReadAsync<InviteResponse>(response);
        return invite.Code;
    }

    public async Task<EnrollResponse> EnrollAsync(string inviteCode, string machineName)
    {
        var response = await PostJsonAsync(
            "/api/enroll",
            new EnrollRequest(inviteCode, machineName),
            token: null);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, $"用邀请码 {inviteCode} 加入应当成功");
        return await ReadAsync<EnrollResponse>(response);
    }

    public static string Sha256Hex(byte[] content) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>同时写真实控制台（便于读 dotnet test 日志）与捕获缓冲；写入加锁，因为 Kestrel 在别的线程写日志。</summary>
    private sealed class TeeWriter : TextWriter
    {
        private readonly TextWriter _forward;
        private readonly StringBuilder _buffer;
        private readonly object _gate;

        public TeeWriter(TextWriter forward, StringBuilder buffer, object gate)
        {
            _forward = forward;
            _buffer = buffer;
            _gate = gate;
        }

        public override Encoding Encoding => _forward.Encoding;

        public override void Write(char value)
        {
            lock (_gate)
            {
                _forward.Write(value);
                _buffer.Append(value);
            }
        }

        public override void Write(string? value)
        {
            lock (_gate)
            {
                _forward.Write(value);
                _buffer.Append(value);
            }
        }

        public override void WriteLine(string? value)
        {
            lock (_gate)
            {
                _forward.WriteLine(value);
                _buffer.Append(value).Append('\n');
            }
        }

        public override void Flush() => _forward.Flush();
    }
}
