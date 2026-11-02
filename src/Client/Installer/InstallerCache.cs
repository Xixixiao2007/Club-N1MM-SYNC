namespace ClubN1MM.Client.Installer;

/// <summary>
/// 程序包缓存目录：<c>%LOCALAPPDATA%\ClubN1MM\cache</c>（SPEC §5.5 第 1 步 / T4 AC1）。
///
/// 文件名规则是**票面钉死**的 <c>&lt;sha256&gt;.exe</c>：内容寻址，天然幂等 ——
/// 同一份包重复下载落到同一路径，不需要"清理旧文件"的逻辑。
/// 目录可注入（测试用临时目录），默认值即票面路径。
/// </summary>
public sealed class InstallerCache
{
    public const string ProductFolderName = "ClubN1MM";

    public const string CacheFolderName = "cache";

    /// <summary>下载中途用的后缀：校验通过才改名成 <c>.exe</c>，避免"半截文件被当成可装包"。</summary>
    public const string PartialSuffix = ".part";

    public InstallerCache(string? root = null)
    {
        Root = string.IsNullOrWhiteSpace(root) ? DefaultRoot : root;
    }

    /// <summary>票面路径：<c>%LOCALAPPDATA%\ClubN1MM\cache</c>。</summary>
    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ProductFolderName,
        CacheFolderName);

    public string Root { get; }

    /// <summary>确保目录存在并返回它。目录建不出来就让异常上抛（不能假装有缓存）。</summary>
    public string EnsureRoot()
    {
        Directory.CreateDirectory(Root);
        return Root;
    }

    /// <summary>
    /// 某个包的缓存路径。<paramref name="sha256"/> 必须先通过形状校验 ——
    /// 否则服务器下发一个带 <c>..</c> 的值就能把文件写到缓存目录外面。
    /// </summary>
    public string PathForSha256(string sha256)
    {
        if (!Sha256Hex.IsWellFormed(sha256))
        {
            throw new ArgumentException(
                $"sha256 必须是 64 位十六进制（服务器下发了非法值，拒绝拼路径）：{sha256 ?? "<null>"}",
                nameof(sha256));
        }

        return Path.Combine(Root, Sha256Hex.Normalize(sha256) + ".exe");
    }

    /// <summary>下载中途文件路径（<c>&lt;sha256&gt;.exe.part</c>）。</summary>
    public string PartialPathForSha256(string sha256) => PathForSha256(sha256) + PartialSuffix;
}
