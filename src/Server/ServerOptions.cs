using System.Globalization;
using ClubN1MM.Server.Bootstrap;

namespace ClubN1MM.Server;

/// <summary>
/// 启动参数（SPEC §6：监听地址/端口、数据目录、初始管理员邀请码）。
/// 监听地址/端口交给 ASP.NET Core 标准的 <c>--urls</c>（D5：不假设公网可达）。
/// </summary>
public sealed class ServerOptions
{
    public required string DataDir { get; init; }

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
