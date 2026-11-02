using System.Globalization;
using ClubN1MM.Server.Bootstrap;

namespace ClubN1MM.Server;

/// <summary>
/// 启动参数（SPEC §6：监听地址/端口、数据目录、初始管理员邀请码）。
/// 监听地址/端口交给 ASP.NET Core 标准的 <c>--urls</c>（D5：不假设公网可达）。
/// </summary>
public sealed class ServerOptions
{
    /// <summary>
    /// D17 允许服务端抓取的第一份数据（分区表）的**默认**来源。
    /// 这是配置项的默认值，不是抓取逻辑里的常量：真正使用时一律取自 <see cref="DataCtyUrl"/>。
    /// URL 与「纯 HTTP」这一事实见 .scratch/evidence/R1-data-sources.md §1.1（实测 200）。
    /// </summary>
    public const string DefaultCtyUrl = "http://www.country-files.com/cty/wl_cty.dat";

    /// <summary>
    /// D17 允许服务端抓取的第二份数据（呼号校验表）的**默认**来源（同上：仅作配置默认）。
    /// 实测该上游的 ETag 就等于内容 sha256（R1 §2.2），这是 AC3 短路的基础。
    /// </summary>
    public const string DefaultScpUrl = "http://www.supercheckpartial.com/MASTER.SCP";

    public required string DataDir { get; init; }

    /// <summary>
    /// `wl_cty.dat` 的来源 URL（T8 AC1：不写死在抓取代码里）。
    /// 配置键 `data-cty-url`，环境变量 `CLUBN1MM_DATA_CTY_URL`。
    /// </summary>
    public string DataCtyUrl { get; init; } = DefaultCtyUrl;

    /// <summary>
    /// `MASTER.SCP` 的来源 URL（T8 AC1 同上）。
    /// 配置键 `data-scp-url`，环境变量 `CLUBN1MM_DATA_SCP_URL`。
    /// </summary>
    public string DataScpUrl { get; init; } = DefaultScpUrl;

    /// <summary>可预置的管理员邀请码；为空则首次启动自动生成并打印（SPEC §8 开放项，两种都支持）。</summary>
    public string? AdminInviteCode { get; init; }

    public TimeSpan AdminInviteTtl { get; init; } = AdminBootstrap.DefaultAdminInviteTtl;

    public string DatabasePath => Path.Combine(DataDir, "clubn1mm.db");

    public static ServerOptions FromConfiguration(IConfiguration configuration)
    {
        var dataDir = FirstNonEmpty(
            configuration["data-dir"],
            configuration["CLUBN1MM_DATA_DIR"],
            Environment.GetEnvironmentVariable("CLUBN1MM_DATA_DIR"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ClubN1MM",
                "server"));

        var ttlMinutes = 0;
        var ttlText = FirstNonEmpty(
            configuration["admin-invite-ttl-minutes"],
            Environment.GetEnvironmentVariable("CLUBN1MM_ADMIN_INVITE_TTL_MINUTES"));
        if (!string.IsNullOrWhiteSpace(ttlText)
            && int.TryParse(ttlText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && parsed > 0)
        {
            ttlMinutes = parsed;
        }

        return new ServerOptions
        {
            DataDir = Path.GetFullPath(dataDir!),
            // T8 AC1：两份数据的来源一律可配（配置键 → 环境变量 → 默认值）
            DataCtyUrl = FirstNonEmpty(
                configuration["data-cty-url"],
                Environment.GetEnvironmentVariable("CLUBN1MM_DATA_CTY_URL"),
                DefaultCtyUrl)!,
            DataScpUrl = FirstNonEmpty(
                configuration["data-scp-url"],
                Environment.GetEnvironmentVariable("CLUBN1MM_DATA_SCP_URL"),
                DefaultScpUrl)!,
            AdminInviteCode = FirstNonEmpty(
                configuration["admin-invite-code"],
                Environment.GetEnvironmentVariable("CLUBN1MM_ADMIN_INVITE_CODE")),
            AdminInviteTtl = ttlMinutes > 0
                ? TimeSpan.FromMinutes(ttlMinutes)
                : AdminBootstrap.DefaultAdminInviteTtl,
        };
    }

    private static string? FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
