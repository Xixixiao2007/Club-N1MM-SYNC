using System.Text;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// AC1 的落盘部分：settings.json 里**不能**出现令牌明文；重新读回要能解密出原令牌。
/// 每个测试用独立临时目录，绝不动真实的 %LOCALAPPDATA%\ClubN1MM。
/// </summary>
[TestClass]
public sealed class ClientSettingsStoreTests
{
    private const string SampleToken = "tok_Q8wEr7Ty6Ui5Op4As3Df2Gh1Jk0Lz";

    private string _tempRoot = null!;

    [TestInitialize]
    public void CreateTempRoot()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClubN1MM-T3-tests", Guid.NewGuid().ToString("N"));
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

    private static ClientSettings NewSettings() => new()
    {
        ServerUrl = "http://club.example:8080",
        DeviceId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
        Role = DeviceRole.Member,
        CanUpload = true,
    };

    [TestMethod]
    public void AC1_saved_file_never_contains_the_plaintext_token()
    {
        var store = NewStore();

        store.Save(NewSettings(), SampleToken);

        var raw = File.ReadAllText(store.SettingsFilePath);
        Assert.IsFalse(
            raw.Contains(SampleToken, StringComparison.Ordinal),
            $"settings.json 里出现了令牌明文：{raw}");
        Assert.IsTrue(raw.Length > 0);
    }

    [TestMethod]
    public void AC1_roundtrip_persists_settings_and_recovers_the_token()
    {
        var store = NewStore();
        var settings = NewSettings();

        store.Save(settings, SampleToken);

        var loaded = store.Load();
        Assert.IsNotNull(loaded);
        Assert.AreEqual(settings.ServerUrl, loaded!.ServerUrl);
        Assert.AreEqual(settings.DeviceId, loaded.DeviceId);
        Assert.AreEqual(DeviceRole.Member, loaded.Role);
        Assert.IsTrue(loaded.CanUpload);
        Assert.IsFalse(string.IsNullOrWhiteSpace(loaded.TokenProtectedBase64));

        Assert.AreEqual(SampleToken, store.LoadDeviceToken());
    }

    [TestMethod]
    public void AC1_settings_file_is_created_under_the_given_directory_with_snake_case_keys()
    {
        var store = NewStore();

        store.Save(NewSettings(), SampleToken);

        Assert.IsTrue(File.Exists(store.SettingsFilePath));
        Assert.AreEqual(
            Path.Combine(_tempRoot, "ClubN1MM", "settings.json"),
            store.SettingsFilePath,
            "SPEC 5.2 要求落在 %LOCALAPPDATA%\\ClubN1MM\\settings.json（这里注入了临时根）");

        var raw = File.ReadAllText(store.SettingsFilePath);
        // 与 API 同一条 JSON 约定（ClubJson = snake_case + camelCase 枚举），避免两套风格
        StringAssert.Contains(raw, "server_url");
        StringAssert.Contains(raw, "device_id");
        StringAssert.Contains(raw, "token_protected_base64");
        StringAssert.Contains(raw, "member");
    }

    [TestMethod]
    public void AC1_save_creates_missing_directories()
    {
        var nested = new ClientSettingsStore(
            new DpapiTokenProtector(),
            Path.Combine(_tempRoot, "a", "b", "c"));

        Assert.IsFalse(Directory.Exists(nested.DirectoryPath));
        nested.Save(NewSettings(), SampleToken);
        Assert.IsTrue(Directory.Exists(nested.DirectoryPath));
        Assert.AreEqual(SampleToken, nested.LoadDeviceToken());
    }

    [TestMethod]
    public void Load_returns_null_and_no_token_when_nothing_saved()
    {
        var store = NewStore();

        Assert.IsFalse(store.Exists);
        Assert.IsNull(store.Load());
        Assert.IsNull(store.LoadDeviceToken());
    }

    [TestMethod]
    public void LoadDeviceToken_returns_null_when_the_blob_cannot_be_decrypted()
    {
        var store = NewStore();
        store.Save(NewSettings(), SampleToken);

        // 模拟令牌损坏 / 换机：直接把文件里的 base64 换成垃圾（不引入测试专用写入口）
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(store.SettingsFilePath))!;
        node["token_protected_base64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("not-a-dpapi-blob"));
        File.WriteAllText(store.SettingsFilePath, node.ToJsonString());

        Assert.IsNull(store.LoadDeviceToken(), "解不开就必须返回 null，不得回退到明文或猜");
        // 设置本身仍可读（只是令牌不可用）→ 上层可提示重新 enroll
        Assert.IsNotNull(store.Load());
    }

    [TestMethod]
    public void Save_overwrites_atomically_and_leaves_no_temporary_files()
    {
        var store = NewStore();
        store.Save(NewSettings(), SampleToken);
        store.Save(NewSettings() with { ServerUrl = "http://other.example:9090" }, "tok_second");

        Assert.AreEqual("http://other.example:9090", store.Load()!.ServerUrl);
        Assert.AreEqual("tok_second", store.LoadDeviceToken());

        var leftovers = Directory.GetFiles(store.DirectoryPath, "*.tmp", SearchOption.TopDirectoryOnly);
        Assert.AreEqual(0, leftovers.Length, $"不应留下临时文件：{string.Join(", ", leftovers)}");
    }

    [TestMethod]
    public void Default_directory_is_local_appdata_clubn1mm()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ClubN1MM");

        var store = new ClientSettingsStore(new DpapiTokenProtector());

        Assert.AreEqual(expected, store.DirectoryPath);
    }
}
