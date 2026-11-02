using System.Diagnostics;

namespace ClubN1MM.Client.Versioning;

/// <summary>
/// 回退路径：读 <c>N1MMLogger.net.exe</c> 的 Win32 版本资源 `FileVersion`（SPEC §5.3 路径②，本机实测可读）。
///
/// 用 <see cref="FileVersionInfo"/> 而不是从文件名/目录名解析 —— 后者是猜测。
/// 路径可注入：生产用票面给的安装目录，测试用本程序集自己的真版本资源。
/// </summary>
public sealed class ExeFileVersionReader : IInstalledVersionReader
{
    /// <summary>票面给的默认主程序路径（与 CONTEXT.md 环境事实一致）。</summary>
    public const string DefaultExePath = @"C:\Program Files (x86)\N1MM Logger+\N1MMLogger.net.exe";

    private readonly string _exePath;

    public ExeFileVersionReader(string? exePath = null)
    {
        _exePath = exePath ?? DefaultExePath;
    }

    public string SourceName => "exe FileVersion";

    public bool TryRead(out N1mmVersion version, out string diagnostic)
    {
        version = N1mmVersion.Zero;

        if (!File.Exists(_exePath))
        {
            diagnostic = $"文件不存在：{_exePath}";
            return false;
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(_exePath);
            var raw = info.FileVersion;

            if (string.IsNullOrWhiteSpace(raw))
            {
                diagnostic = $"{Path.GetFileName(_exePath)} 没有 FileVersion 版本资源";
                return false;
            }

            if (!N1mmVersion.TryParse(raw, out version))
            {
                diagnostic = $"FileVersion 无法解析为四段版本号：{raw}";
                return false;
            }

            diagnostic = $"读自 {_exePath} 的 FileVersion";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            diagnostic = $"读取 FileVersion 失败：{ex.GetType().Name} {ex.Message}";
            return false;
        }
    }
}
