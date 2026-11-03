using Microsoft.Win32;

namespace ClubN1MM.Client.Config;

/// <summary>
/// 读 <c>HKCU\Software\N1MM Logger+\UserDir</c> 定位本机 N1MM 目录；缺失时回退到
/// <c>%USERPROFILE%\Documents\N1MM Logger+</c> 并带上"N1MM 需先运行一次"的提示（AC6）。
///
/// <para>为什么回退还要给提示：注册表键缺失几乎总意味着 N1MM 还没运行过 ——
/// 那时回退目录里也不会有 ini，下一步就该是"先去跑一次 N1MM"，而不是让用户在
/// 一个空目录上空转。提示由 <see cref="RunOnceHint"/> 统一措辞，编排层原样带进结论。</para>
/// </summary>
public sealed class N1mmUserDirectoryLocator : IN1mmUserDirectoryLocator
{
    /// <summary>注册表键路径（相对 <c>HKEY_CURRENT_USER</c>）。</summary>
    public const string RegistryKeyPath = @"Software\N1MM Logger+";

    /// <summary>注册表值名。</summary>
    public const string RegistryValueName = "UserDir";

    /// <summary>注册表缺失时的固定提示（AC6 要求的那句话）。</summary>
    public const string RunOnceHint = "N1MM 需先运行一次";

    private readonly Func<string?> _readRegistryUserDir;
    private readonly Func<string> _fallbackDirectory;

    /// <summary>
    /// 生产构造：读真注册表、用真 <c>%USERPROFILE%</c>。
    /// 测试构造：注入两个 <see cref="Func{TResult}"/>，一个碰注册表都不碰。
    /// </summary>
    /// <param name="readRegistryUserDir">读注册表值；返回 null/空白 = 键缺失。</param>
    /// <param name="fallbackDirectory">回退目录；省略即 <see cref="DefaultFallbackDirectory"/>。</param>
    public N1mmUserDirectoryLocator(
        Func<string?>? readRegistryUserDir = null,
        Func<string>? fallbackDirectory = null)
    {
        _readRegistryUserDir = readRegistryUserDir ?? ReadUserDirFromRegistry;
        _fallbackDirectory = fallbackDirectory ?? DefaultFallbackDirectory;
    }

    /// <summary>SPEC 钉死的回退目录：<c>%USERPROFILE%\Documents\N1MM Logger+</c>。</summary>
    public static string DefaultFallbackDirectory()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Documents",
            "N1MM Logger+");

    public N1mmUserDirectory Resolve()
    {
        string? fromRegistry;
        try
        {
            fromRegistry = _readRegistryUserDir();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                       or UnauthorizedAccessException
                                       or IOException
                                       or System.PlatformNotSupportedException)
        {
            // 读不到注册表就退到回退目录，绝不猜一个"大概是这个"的路径
            fromRegistry = null;
        }

        if (!string.IsNullOrWhiteSpace(fromRegistry))
        {
            return new N1mmUserDirectory(
                fromRegistry!,
                FromRegistry: true,
                $"读自注册表 HKCU\\{RegistryKeyPath} 的 {RegistryValueName}");
        }

        var fallback = _fallbackDirectory();
        return new N1mmUserDirectory(
            fallback,
            FromRegistry: false,
            $"{RunOnceHint}（注册表 HKCU\\{RegistryKeyPath} 的 {RegistryValueName} 缺失，已回退到 {fallback}）");
    }

    private static string? ReadUserDirFromRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, writable: false);
        return key?.GetValue(RegistryValueName) as string;
    }
}
