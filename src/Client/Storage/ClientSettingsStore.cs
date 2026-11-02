using System.Text;
using System.Text.Json;
using ClubN1MM.Client.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Storage;

/// <summary>
/// device 身份与设置的本地存储（SPEC §5.2 第 3 步 / AC1）。
///
/// 这个类的唯一职责边界很硬：**令牌进这里，出这里，永远不以明文形式经过磁盘**。
/// 加密/解密都封在内部，调用方只能拿明文 token 和拿密文 base64，不能自己决定怎么存 ——
/// 否则哪天有人"为了方便"加个明文回退路径，AC1 就静默失效了。
/// </summary>
public sealed class ClientSettingsStore
{
    private const string SettingsFileName = "settings.json";
    private const string TemporarySuffix = ".tmp";

    private readonly ITokenProtector _protector;
    private readonly JsonSerializerOptions _jsonOptions;

    /// <param name="protector">令牌保护器（生产/测试都用 DPAPI 实现）。</param>
    /// <param name="directory">存储目录；省略即 <c>%LOCALAPPDATA%\ClubN1MM</c>（测试注入临时目录）。</param>
    public ClientSettingsStore(ITokenProtector protector, string? directory = null)
    {
        ArgumentNullException.ThrowIfNull(protector);
        _protector = protector;
        DirectoryPath = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory() : directory!;
        _jsonOptions = ClubJson.Options;
    }

    public string DirectoryPath { get; }

    public string SettingsFilePath => Path.Combine(DirectoryPath, SettingsFileName);

    public bool Exists => File.Exists(SettingsFilePath);

    /// <summary>SPEC §5.2 规定的目录。</summary>
    public static string DefaultDirectory()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ClubN1MM");

    /// <summary>读设置；文件不存在或内容损坏都返回 null（由上层决定是否重跑首次运行）。</summary>
    public ClientSettings? Load()
    {
        if (!File.Exists(SettingsFilePath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<ClientSettings>(json, _jsonOptions);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 保存设置 + 令牌。<paramref name="deviceToken"/> 只在此刻以明文存在于内存，
    /// 落盘的是 DPAPI 密文的 base64。
    /// </summary>
    public void Save(ClientSettings settings, string deviceToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceToken);

        var protectedBlob = _protector.Protect(Encoding.UTF8.GetBytes(deviceToken));

        var toWrite = settings with
        {
            TokenProtectedBase64 = Convert.ToBase64String(protectedBlob),
        };

        System.IO.Directory.CreateDirectory(DirectoryPath);

        // 先写临时文件再原子改名：避免掉电/崩溃留下半份 settings.json
        var temporaryPath = SettingsFilePath + TemporarySuffix;
        var json = JsonSerializer.Serialize(toWrite, _jsonOptions);
        File.WriteAllText(temporaryPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporaryPath, SettingsFilePath, overwrite: true);
    }

    /// <summary>
    /// 解密出设备令牌；文件缺失或密文解不开（换机/损坏）都返回 null。
    /// **不**提供任何明文回退路径。
    /// </summary>
    public string? LoadDeviceToken()
    {
        var settings = Load();
        if (settings is null || string.IsNullOrWhiteSpace(settings.TokenProtectedBase64))
        {
            return null;
        }

        try
        {
            var blob = Convert.FromBase64String(settings.TokenProtectedBase64);
            var plaintext = _protector.Unprotect(blob);
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (Exception ex) when (ex is FormatException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            // 解不开就是解不开：交给上层重新 enroll
            return null;
        }
    }
}
