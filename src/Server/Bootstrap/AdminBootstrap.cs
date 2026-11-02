using ClubN1MM.Server.Data;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Bootstrap;

/// <summary>
/// 首次启动的管理员引导（AC1）。
///
/// 没有管理员就没有任何入口能签发邀请码，所以第一个管理员必须由服务端自己在启动时给出：
/// 打印到控制台（SPEC §6）。邀请码只存散列，因此这里**只在该次启动确实签发时才打印**。
/// </summary>
public static class AdminBootstrap
{
    /// <summary>首次启动签发管理员邀请码的默认有效期。</summary>
    public static readonly TimeSpan DefaultAdminInviteTtl = TimeSpan.FromDays(7);

    /// <summary>控制台里标识这一行的稳定文案，供操作者与集成测试识别（AC1）。</summary>
    public const string InviteCodeLabel = "管理员邀请码";

    public static void EnsureAdminInvite(
        DeviceRepository devices,
        InviteRepository invites,
        string? presetCode,
        TimeSpan ttl,
        DateTimeOffset now,
        TextWriter output)
    {
        if (devices.AnyAdminExists())
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(presetCode))
        {
            var normalized = presetCode.Trim();
            invites.Insert(
                TokenCodec.Hash(normalized),
                DeviceRole.Admin,
                canUpload: true,
                now,
                now.Add(ttl));

            PrintInvite(output, normalized, now.Add(ttl), source: "由 --admin-invite-code 预置");
            return;
        }

        // 已有未消费且未过期的管理员邀请码：明文已经不可恢复（库里只有散列），
        // 必须让人去首次启动输出里找，或显式用 --admin-invite-code 重新预置。
        if (invites.HasUsableAdminInvite(now))
        {
            output.WriteLine(
                $"[ClubN1MM] 已存在未使用的{InviteCodeLabel}（明文只在签发时显示过一次）。" +
                "若已丢失，请用 --admin-invite-code 重新预置一个。");
            return;
        }

        var code = TokenCodec.NewInviteCode();
        var expiresAt = now.Add(ttl);
        invites.Insert(TokenCodec.Hash(code), DeviceRole.Admin, canUpload: true, now, expiresAt);

        PrintInvite(output, code, expiresAt, source: "本次启动自动生成");
    }

    private static void PrintInvite(TextWriter output, string code, DateTimeOffset expiresAt, string source)
    {
        output.WriteLine("============================================================");
        output.WriteLine("[ClubN1MM] 服务端首次启动，还没有任何管理员设备。");
        output.WriteLine($"[ClubN1MM] {InviteCodeLabel}: {code}");
        output.WriteLine($"[ClubN1MM] 用途: 在客户端「加入俱乐部」时输入一次，换取管理员设备令牌。");
        output.WriteLine($"[ClubN1MM] 有效期至: {expiresAt:yyyy-MM-dd HH:mm:ss} UTC（{source}）");
        output.WriteLine("============================================================");
        output.Flush();
    }
}
