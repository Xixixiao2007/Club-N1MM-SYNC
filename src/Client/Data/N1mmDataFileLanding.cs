namespace ClubN1MM.Client.Data;

/// <summary>
/// 一个数据文件：服务端清单里的名字 → N1MM 用户目录里的落点（C12 AC3）。
/// </summary>
/// <param name="ServerFilename">服务端清单里出现的文件名（白名单的规范拼写）。</param>
/// <param name="LandingFilename">磁盘上的规范文件名。<b>只是规范名</b>：真正落盘时优先用磁盘既有拼写
/// （见 <see cref="IDataFileSystem.ResolveExistingPath"/> 与票内「实施口径」第 2 条）。</param>
/// <param name="LandingFolder">落点子目录（相对 N1MM 用户目录）。</param>
public sealed record N1mmDataFile(string ServerFilename, string LandingFilename, string LandingFolder);

/// <summary>
/// **文件名 → 落点**的唯一起点（C12 AC3）。数据即事实，不写分支 —— 与 <c>N1mmIniWhitelist</c> 同风格，
/// 便于人工复核，也便于哪天多一个数据文件时只改这张表。
///
/// <para>落点由第零步取证决定（`.scratch/evidence/C12-data-landing.md`），三条独立证据：
/// ① 真目录里两个文件各恰好一份，都在 <c>UserDir\SupportFiles\</c>；
/// ② <c>N1MMLogger.net.exe</c> 内置帮助文本写死 <c>C:\Users\{user}\Documents\N1MM Logger+\SupportFiles</c>，
///    并有专用属性 <c>get_FolderPathUserSupportFiles</c>；
/// ③ <c>RevisionHistory.txt</c> 记载 N1MM 自己"new master.scp is downloaded"、随版本就地更新这两个文件。</para>
///
/// <para><b>为什么是白名单而不是"服务器给什么就写什么"</b>：数据包来自上传通道（D2/D3），
/// 把任意文件名写进用户目录 = 把上传者提权成本机文件写入。这是安全边界，不是风格。</para>
/// </summary>
public static class N1mmDataFileLanding
{
    /// <summary>落点子目录名。证据：本机 <c>UserDir\SupportFiles\</c> 就是这两个文件的家。</summary>
    public const string SupportFilesFolder = "SupportFiles";

    /// <summary>
    /// 白名单（唯一出处）。<c>ServerFilename</c> 是服务端清单里的拼写（C1 契约：`MASTER.SCP` → `wl_cty.dat`），
    /// <c>LandingFilename</c> 是本机磁盘上的规范拼写（本机实测为小写 `master.scp`）。
    /// </summary>
    private static readonly N1mmDataFile[] Whitelist =
    [
        new("wl_cty.dat", "wl_cty.dat", SupportFilesFolder),
        new("MASTER.SCP", "master.scp", SupportFilesFolder),
    ];

    /// <summary>白名单里的全部数据文件。</summary>
    public static IReadOnlyList<N1mmDataFile> All => Whitelist;

    /// <summary>
    /// 服务端文件名 → 白名单条目。<b>大小写不敏感</b>：N1MM 自己的文档同时写 <c>wl_cty.dat</c>/<c>WL_CTY.DAT</c>
    /// 与 <c>master.scp</c>/<c>Master.scp</c>，Windows 文件系统也不敏感 —— 认哪种大小写都不改变落点，
    /// 拒掉反而会造出"同一份文件因大小写不同而拒绝"的假失败。
    /// </summary>
    public static bool TryResolve(string? serverFilename, out N1mmDataFile file)
    {
        if (!string.IsNullOrWhiteSpace(serverFilename))
        {
            foreach (var candidate in Whitelist)
            {
                if (string.Equals(candidate.ServerFilename, serverFilename.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    file = candidate;
                    return true;
                }
            }
        }

        file = null!;
        return false;
    }

    /// <summary>N1MM 用户目录 → 落点目录（不保证存在；需要时由调用方创建）。</summary>
    public static string FolderPathFor(string userDirectory, N1mmDataFile file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userDirectory);
        ArgumentNullException.ThrowIfNull(file);
        return Path.Combine(userDirectory, file.LandingFolder);
    }

    /// <summary>N1MM 用户目录 → 落点文件（用规范拼写；磁盘已有别的拼写时以既有拼写为准）。</summary>
    public static string PathFor(string userDirectory, N1mmDataFile file)
        => Path.Combine(FolderPathFor(userDirectory, file), file.LandingFilename);
}
