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

    /// <summary>
    /// 读设置；文件不存在或内容损坏都返回 null（由上层决定是否重跑首次运行）。
    /// 想区分这两种情况（T14 C7：`--check` 的措辞要点得准）就用 <see cref="LoadWithStatus"/>。
    /// </summary>
    public ClientSettings? Load() => LoadWithStatus().Settings;

    /// <summary>
    /// 读设置并**说明**这一读的结局（T14 C7）。
    /// <para>「文件不存在」= 本机还没完成首次运行（未注册）；「文件在但读/解析失败」= 配置损坏。
    /// 这两件事的下一步动作不同（重新走首次运行 vs 先去查文件怎么坏的），所以必须分开报。</para>
    /// </summary>
    public SettingsLoadResult LoadWithStatus()
    {
        if (!File.Exists(SettingsFilePath))
        {
            return SettingsLoadResult.Missing(SettingsFilePath);
        }

        try
        {
            var json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<ClientSettings>(json, _jsonOptions);

            // "null" 也是合法 JSON，但它不是一份设置：归到损坏，而不是当成"没注册"
            return settings is null
                ? SettingsLoadResult.Corrupt($"{SettingsFilePath} 的内容是 JSON null，不是一份设置")
                : SettingsLoadResult.Ok(settings);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return SettingsLoadResult.Corrupt(
                $"{SettingsFilePath} 无法读取或解析（{ex.GetType().Name}：{ex.Message}）");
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
    /// 想区分「没有令牌」与「密文解不开」就用 <see cref="LoadDeviceTokenWithStatus"/>。
    /// </summary>
    public string? LoadDeviceToken() => LoadDeviceTokenWithStatus().Token;

    /// <summary>
    /// 解密设备令牌并**说明**这一读的结局（T14 C7）。
    /// <list type="bullet">
    ///   <item><see cref="DeviceTokenLoadStatus.Missing"/>：设置里根本没有令牌（还没登记过）；</item>
    ///   <item><see cref="DeviceTokenLoadStatus.Corrupt"/>：有密文，但 base64 非法 / DPAPI 解不开（换机、文件被截断/改坏）。</item>
    /// </list>
    /// 两种都让上层去重新 enroll，但**原因不同**，运维看到的话应该不一样。
    /// </summary>
    public DeviceTokenLoadResult LoadDeviceTokenWithStatus()
    {
        var loaded = LoadWithStatus();

        // 设置本身就坏/就不在：令牌这一层不重复报，把上层的结论原样往上传
        if (loaded.Status == SettingsLoadStatus.Missing)
        {
            return DeviceTokenLoadResult.Missing($"没有 {SettingsFilePath}（本机尚未完成首次运行）");
        }

        if (loaded.Status == SettingsLoadStatus.Corrupt)
        {
            return DeviceTokenLoadResult.Corrupt(loaded.Detail);
        }

        var protectedBase64 = loaded.Settings!.TokenProtectedBase64;
        if (string.IsNullOrWhiteSpace(protectedBase64))
        {
            return DeviceTokenLoadResult.Missing($"{SettingsFilePath} 里没有设备令牌");
        }

        try
        {
            var blob = Convert.FromBase64String(protectedBase64);
            var plaintext = _protector.Unprotect(blob);
            var token = Encoding.UTF8.GetString(plaintext);
            return string.IsNullOrWhiteSpace(token)
                ? DeviceTokenLoadResult.Missing($"{SettingsFilePath} 里的设备令牌是空的")
                : DeviceTokenLoadResult.Ok(token);
        }
        catch (Exception ex) when (ex is FormatException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            // 解不开就是解不开：交给上层重新 enroll
            return DeviceTokenLoadResult.Corrupt(
                $"{SettingsFilePath} 里的设备令牌无法解密（{ex.GetType().Name}；换机或密文损坏都会这样）");
        }
    }
}

/// <summary>读 settings.json 的三种结局（T14 C7：把「没有」与「坏了」分开）。</summary>
public enum SettingsLoadStatus
{
    /// <summary>读到了。</summary>
    Ok,

    /// <summary>文件不存在：本机还没完成首次运行（未注册）。</summary>
    Missing,

    /// <summary>文件在，但读不出来 / 不是合法 JSON / 是 JSON null：配置损坏。</summary>
    Corrupt,
}

/// <summary>一次 <see cref="ClientSettingsStore.LoadWithStatus"/> 的结果；<see cref="Detail"/> 是**可读原因**（不含前缀，措辞由调用方定）。</summary>
public sealed record SettingsLoadResult(SettingsLoadStatus Status, ClientSettings? Settings, string Detail)
{
    public static SettingsLoadResult Ok(ClientSettings settings) => new(SettingsLoadStatus.Ok, settings, string.Empty);

    public static SettingsLoadResult Missing(string path) => new(SettingsLoadStatus.Missing, null, $"没有 {path}");

    public static SettingsLoadResult Corrupt(string detail) => new(SettingsLoadStatus.Corrupt, null, detail);
}

/// <summary>读设备令牌的三种结局（T14 C7：把「没有」与「解不开」分开）。</summary>
public enum DeviceTokenLoadStatus
{
    /// <summary>解出来了。</summary>
    Ok,

    /// <summary>设置里没有令牌 / 令牌为空 / 设置文件本身不存在。</summary>
    Missing,

    /// <summary>有密文但 base64 非法、或 DPAPI 解不开（换机、文件被截断/改坏）。</summary>
    Corrupt,
}

/// <summary>一次 <see cref="ClientSettingsStore.LoadDeviceTokenWithStatus"/> 的结果；<see cref="Detail"/> 是可读原因。</summary>
public sealed record DeviceTokenLoadResult(DeviceTokenLoadStatus Status, string? Token, string Detail)
{
    public static DeviceTokenLoadResult Ok(string token) => new(DeviceTokenLoadStatus.Ok, token, string.Empty);

    public static DeviceTokenLoadResult Missing(string detail) => new(DeviceTokenLoadStatus.Missing, null, detail);

    public static DeviceTokenLoadResult Corrupt(string detail) => new(DeviceTokenLoadStatus.Corrupt, null, detail);
}
