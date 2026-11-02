using Microsoft.Win32;

namespace ClubN1MM.Client.Versioning;

/// <summary>
/// 读注册表 <c>...\Uninstall\N1MM Logger+</c> 的 `DisplayVersion`（SPEC §5.3 路径①，本机实测可读）。
///
/// 用 <see cref="RegistryView.Registry64"/> 打开：客户端是 AnyCPU/64 位进程，
/// 而 N1MM 是 32 位程序，卸载信息在 <c>WOW6432Node</c> 下 —— 直接按票面给的完整路径读
/// 比依赖 32/64 位重定向更可控。键路径与值名都可注入，便于用真注册表键做测试。
/// </summary>
public sealed class RegistryDisplayVersionReader : IInstalledVersionReader
{
    /// <summary>票面钉死的键路径（64 位视图 + 显式 WOW6432Node）。</summary>
    public const string DefaultKeyPath =
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\N1MM Logger+";

    public const string DefaultValueName = "DisplayVersion";

    private readonly string _keyPath;
    private readonly string _valueName;
    private readonly RegistryHive _hive;
    private readonly RegistryView _view;

    public RegistryDisplayVersionReader(
        string keyPath = DefaultKeyPath,
        string valueName = DefaultValueName,
        RegistryHive hive = RegistryHive.LocalMachine,
        RegistryView view = RegistryView.Registry64)
    {
        _keyPath = keyPath;
        _valueName = valueName;
        _hive = hive;
        _view = view;
    }

    public string SourceName => "注册表 DisplayVersion";

    public bool TryRead(out N1mmVersion version, out string diagnostic)
    {
        version = N1mmVersion.Zero;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(_hive, _view);
            using var key = baseKey.OpenSubKey(_keyPath, writable: false);
            if (key is null)
            {
                diagnostic = $"注册表键不存在：{_hive}\\{_keyPath}";
                return false;
            }

            var raw = key.GetValue(_valueName) as string;
            if (string.IsNullOrWhiteSpace(raw))
            {
                diagnostic = $"注册表键存在但没有可用的 {_valueName} 值";
                return false;
            }

            if (!N1mmVersion.TryParse(raw, out version))
            {
                diagnostic = $"{_valueName} 的值无法解析为四段版本号：{raw}";
                return false;
            }

            diagnostic = $"读自 {_hive}\\{_keyPath} 的 {_valueName}";
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // 读不到就是读不到，绝不猜一个值
            diagnostic = $"读取注册表失败：{ex.GetType().Name} {ex.Message}";
            return false;
        }
    }
}
