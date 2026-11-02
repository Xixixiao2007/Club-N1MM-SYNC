using System.Text.RegularExpressions;

namespace ClubN1MM.Server.Data;

/// <summary>
/// D17 允许服务端抓取的两份数据（CONTEXT.md）：<c>wl_cty.dat</c>（分区表）与 <c>MASTER.SCP</c>（呼号校验表）。
/// Call History / UDC **不是**这里的成员：它们无再分发授权，只由客户端提醒（D17）。
/// </summary>
public enum DataFile
{
    /// <summary>分区表，N1MM 实际用的文件名是 <c>wl_cty.dat</c>（不是 <c>cty.dat</c>）。</summary>
    Cty,

    /// <summary>Super Check Partial，文件名 <c>MASTER.SCP</c>（大小写敏感，R1 实测）。</summary>
    Scp,
}

/// <summary>
/// 一份数据源的抓取规格：URL 来自配置（T8 AC1）、校验串模式来自 R1 实测（T8 AC2）。
/// </summary>
public sealed record DataFileSpec(
    DataFile File,
    string Name,
    string Filename,
    string Url,
    Regex VersionPattern,
    string Expectation);

/// <summary>
/// 两份数据的**唯一**规格来源：文件名、校验串、以及 URL 从哪个配置项取。
/// 抓取代码不出现任何 URL 字面量（AC1 的可机械核对点）。
/// </summary>
public static class DataFileCatalog
{
    /// <summary>R1 §2.1 实测：内容里有 <c>=VER20261023</c> 这类标记，格式为 <c>=VER + 发布日</c>。</summary>
    private static readonly Regex CtyVersionPattern =
        new(@"=VER(?<version>\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>R1 §2.2 实测：文件头含 <c># Release 2026.10.30</c>。</summary>
    private static readonly Regex ScpVersionPattern =
        new(@"Release (?<version>\d{4}\.\d{2}\.\d{2})", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>两份数据的枚举顺序（服务端每次检查的固定顺序）。</summary>
    public static IReadOnlyList<DataFile> All { get; } = new[] { DataFile.Cty, DataFile.Scp };

    /// <summary>按配置拼出一份规格；URL 只从这里读（AC1）。</summary>
    public static DataFileSpec For(DataFile file, ServerOptions options) => file switch
    {
        DataFile.Cty => new DataFileSpec(
            DataFile.Cty,
            "cty",
            "wl_cty.dat",
            options.DataCtyUrl,
            CtyVersionPattern,
            "wl_cty.dat 必须含 =VER<数字> 标记（R1 实测形如 =VER20261023）"),
        _ => new DataFileSpec(
            DataFile.Scp,
            "scp",
            "MASTER.SCP",
            options.DataScpUrl,
            ScpVersionPattern,
            "MASTER.SCP 必须含 Release YYYY.MM.DD 行（R1 实测形如 Release 2026.10.30）"),
    };

    /// <summary>在文件内容里找校验串；找到则给出解析后的版本号（AC2 的判定体）。</summary>
    public static bool TryReadVersion(DataFileSpec spec, string content, out string version)
    {
        var match = spec.VersionPattern.Match(content);
        if (!match.Success)
        {
            version = string.Empty;
            return false;
        }

        version = match.Groups["version"].Value;
        return true;
    }
}
