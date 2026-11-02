using System.Text.Json;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Enrollment;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Ui;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// AC1 端到端：首次运行填「服务器地址 + 邀请码」→ POST /enroll → 令牌 DPAPI 加密落盘。
///
/// 只有**对端**是假的（<see cref="LoopbackHttpServer"/>），客户端侧全是真的：
/// 真 HTTP、真 ClubJson、真 DPAPI、真文件落盘、真注册表/exe 版本探测。
/// </summary>
[TestClass]
public sealed class EnrollmentTests
{
    private const string IssuedToken = "tok_Zx8Cv7Bn6Mm5Lk4Jh3Gf2Dd1Ss0Aa";
    private const string InviteCode = "INV-1A2B-3C4D";

    private string _tempRoot = null!;

    [TestInitialize]
    public void CreateTempRoot()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClubN1MM-T3-enroll", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [TestCleanup]
    public void RemoveTempRoot()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // 清理失败不影响测试结论
        }
    }

    private ClientSettingsStore NewStore()
        => new(new DpapiTokenProtector(), Path.Combine(_tempRoot, "ClubN1MM"));

    private static string EnrollResponseJson(Guid deviceId, DeviceRole role = DeviceRole.Member)
        => JsonSerializer.Serialize(new EnrollResponse(deviceId, IssuedToken, role, true), ClubJson.Options);

    private static InstalledVersionProbe FixedProbe(params N1mmVersion[] versions)
        => new(versions.Select((v, i) => (IInstalledVersionReader)new FixedReader($"源{i}", v)).ToArray());

    private static InstalledVersionProbe NotInstalledProbe()
        => new(
            new FixedReader("注册表 DisplayVersion", null),
            new FixedReader("exe FileVersion", null));

    private sealed class FixedReader : IInstalledVersionReader
    {
        private readonly N1mmVersion? _version;

        public FixedReader(string name, N1mmVersion? version)
        {
            SourceName = name;
            _version = version;
        }

        public string SourceName { get; }

        public bool TryRead(out N1mmVersion version, out string diagnostic)
        {
            if (_version is null)
            {
                version = default;
                diagnostic = "未找到";
                return false;
            }

            version = _version.Value;
            diagnostic = "ok";
            return true;
        }
    }

    [TestMethod]
    public async Task AC1_enroll_posts_invite_code_and_machine_name_then_persists_the_device_token()
    {
        var deviceId = Guid.Parse("7f7f7f7f-1111-2222-3333-444444444444");
        using var server = new LoopbackHttpServer(request => request.Target == "/api/enroll"
            ? CannedResponse.Ok(EnrollResponseJson(deviceId))
            : CannedResponse.Status(404, "{}"));

        var store = NewStore();
        var service = new EnrollmentService(store, FixedProbe(N1mmVersion.Parse("1.0.11469")), () => "CLUB-PC-01");

        var outcome = await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        // ① 请求侧：真的 POST 了 /api/enroll，正文是 snake_case 的 invite_code / machine_name
        var request = server.Requests.Single();
        Assert.AreEqual("POST", request.Method);
        Assert.AreEqual("/api/enroll", request.Target);

        using var body = JsonDocument.Parse(request.Body);
        Assert.AreEqual(InviteCode, body.RootElement.GetProperty("invite_code").GetString());
        Assert.AreEqual("CLUB-PC-01", body.RootElement.GetProperty("machine_name").GetString());

        // ② 落盘侧：settings.json 记下设备身份
        Assert.AreEqual(deviceId, outcome.Settings.DeviceId);
        Assert.AreEqual(DeviceRole.Member, outcome.Settings.Role);
        Assert.IsTrue(outcome.Settings.CanUpload);

        var settings = store.Load();
        Assert.IsNotNull(settings);
        Assert.AreEqual(deviceId, settings!.DeviceId);
        Assert.AreEqual(server.BaseAddress.ToString().TrimEnd('/'), settings.ServerUrl);

        // ③ 令牌可用（能解密回原值）
        Assert.AreEqual(IssuedToken, store.LoadDeviceToken());
    }

    [TestMethod]
    public async Task AC1_token_on_disk_is_encrypted_not_plaintext()
    {
        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore();
        var service = new EnrollmentService(store, FixedProbe(N1mmVersion.Parse("1.0.11469")), () => "PC");

        await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        // 磁盘上（含任何同目录文件）都不得出现令牌明文
        foreach (var file in Directory.GetFiles(store.DirectoryPath, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.IsFalse(
                text.Contains(IssuedToken, StringComparison.Ordinal),
                $"{Path.GetFileName(file)} 里出现了令牌明文");
        }

        // 但解密必须能取回原令牌（否则"加密"就变成了"丢失"）
        Assert.AreEqual(IssuedToken, store.LoadDeviceToken());
    }

    [TestMethod]
    public async Task AC1_failed_enrollment_persists_nothing()
    {
        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Status(401, """{"error":"邀请码无效"}"""));
        var store = NewStore();
        var service = new EnrollmentService(store, FixedProbe(N1mmVersion.Parse("1.0.11469")), () => "PC");

        var ex = await Assert.ThrowsExceptionAsync<ApiException>(
            () => service.EnrollAsync(server.BaseAddress.ToString(), "WRONG-CODE"));

        Assert.AreEqual(401, (int)ex.StatusCode);
        Assert.IsFalse(store.Exists, "enroll 失败不得留下半份配置");
        Assert.IsNull(store.LoadDeviceToken());
    }

    [TestMethod]
    public async Task AC1_enrollment_is_idempotently_overwritable_when_re_enrolling()
    {
        var firstDevice = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var secondDevice = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var nextDevice = firstDevice;
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EnrollResponseJson(nextDevice)));

        var store = NewStore();
        var service = new EnrollmentService(store, FixedProbe(N1mmVersion.Parse("1.0.11469")), () => "PC");

        await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);
        Assert.AreEqual(firstDevice, store.Load()!.DeviceId);

        nextDevice = secondDevice; // 管理员重新发码 → 重跑首次运行
        await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        Assert.AreEqual(secondDevice, store.Load()!.DeviceId, "重新 enroll 应覆盖旧设备身份");
        Assert.AreEqual(IssuedToken, store.LoadDeviceToken());
    }

    [TestMethod]
    public async Task AC1_enroll_rejects_bad_server_url_before_touching_the_network()
    {
        var store = NewStore();
        var service = new EnrollmentService(store, NotInstalledProbe(), () => "PC");

        await Assert.ThrowsExceptionAsync<ArgumentException>(
            () => service.EnrollAsync("这不是地址", InviteCode));
        await Assert.ThrowsExceptionAsync<ArgumentException>(
            () => service.EnrollAsync("ftp://club.example", InviteCode));

        Assert.IsFalse(store.Exists);
    }

    [TestMethod]
    public async Task AC1_enroll_rejects_empty_invite_code_without_a_request()
    {
        var reached = 0;
        using var server = new LoopbackHttpServer(_ =>
        {
            reached++;
            return CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid()));
        });
        var service = new EnrollmentService(NewStore(), NotInstalledProbe(), () => "PC");

        await Assert.ThrowsExceptionAsync<ArgumentException>(
            () => service.EnrollAsync(server.BaseAddress.ToString(), "   "));

        Assert.AreEqual(0, reached, "空邀请码不该发请求");
    }

    [TestMethod]
    public async Task AC3_first_run_on_a_machine_without_n1mm_reports_not_installed_and_stores_nothing_extra()
    {
        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore();
        var service = new EnrollmentService(store, NotInstalledProbe(), () => "PC");

        var outcome = await service.EnrollAsync(server.BaseAddress.ToString(), InviteCode);

        Assert.IsFalse(outcome.LocalVersion.IsInstalled, "两处都取不到 → 必须判未安装");
        Assert.IsNull(outcome.LocalVersion.Version, "不得猜测版本号");
        Assert.AreEqual(2, outcome.LocalVersion.Attempts.Count, "两次尝试的诊断都要留档");
    }

    [TestMethod]
    public async Task AC1_first_run_form_reports_the_detected_version_in_its_message()
    {
        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore();
        var service = new EnrollmentService(store, FixedProbe(N1mmVersion.Parse("1.0.11469")), () => "PC");
        var controller = new FirstRunController(service);

        var result = await controller.SubmitAsync(server.BaseAddress.ToString(), InviteCode);

        Assert.IsTrue(result.Success, result.Message);
        StringAssert.Contains(result.Message, "1.0.11469");
        Assert.IsFalse(result.Message.Contains("未安装", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task AC3_first_run_form_message_says_not_installed_and_points_at_official_installer()
    {
        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Ok(EnrollResponseJson(Guid.NewGuid())));
        var store = NewStore();
        var service = new EnrollmentService(store, NotInstalledProbe(), () => "PC");
        var controller = new FirstRunController(service);

        var result = await controller.SubmitAsync(server.BaseAddress.ToString(), InviteCode);

        Assert.IsTrue(result.Success, "enroll 本身成功；只是本机没装 N1MM");
        StringAssert.Contains(result.Message, "未安装");
        // SPEC 5.2 第 2 步：未安装时提示"先装一次官方版"，**不静默安装**
        StringAssert.Contains(result.Message, "官方");
    }

    [TestMethod]
    public async Task First_run_form_message_explains_a_rejected_invite_code()
    {
        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Status(409, """{"error":"邀请码已被使用"}"""));
        var service = new EnrollmentService(NewStore(), NotInstalledProbe(), () => "PC");
        var controller = new FirstRunController(service);

        var result = await controller.SubmitAsync(server.BaseAddress.ToString(), InviteCode);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Message, "邀请码已被使用");
    }
}
