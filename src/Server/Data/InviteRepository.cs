using ClubN1MM.Shared;

namespace ClubN1MM.Server.Data;

/// <summary>一次性邀请码（D11）。库里只有散列。</summary>
public sealed record Invite(
    string CodeHash,
    DeviceRole Role,
    bool CanUpload,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    Guid? UsedBy,
    DateTimeOffset? UsedAt)
{
    public bool IsUsed => UsedAt is not null;

    public bool IsExpiredAt(DateTimeOffset now) => now >= ExpiresAt;
}

public sealed class InviteRepository
{
    private readonly SqliteDatabase _database;

    public InviteRepository(SqliteDatabase database) => _database = database;

    public void Insert(string codeHash, DeviceRole role, bool canUpload, DateTimeOffset now, DateTimeOffset expiresAt) =>
        _database.Execute(
            """
            INSERT INTO invites (code_hash, role, can_upload, created_at, expires_at, used_by, used_at)
            VALUES (@codeHash, @role, @canUpload, @createdAt, @expiresAt, NULL, NULL);
            """,
            SqlParam.Text("codeHash", codeHash),
            SqlParam.Text("role", DeviceRepository.RoleToText(role)),
            SqlParam.Bool("canUpload", canUpload),
            SqlParam.Timestamp("createdAt", now),
            SqlParam.Timestamp("expiresAt", expiresAt));

    public Invite? Find(string codeHash)
    {
        var row = _database.QuerySingle(
            "SELECT code_hash, role, can_upload, created_at, expires_at, used_by, used_at FROM invites WHERE code_hash = @codeHash;",
            SqlParam.Text("codeHash", codeHash));

        return row is null ? null : Map(row);
    }

    /// <summary>
    /// 一次性消费：只有 <c>used_at IS NULL</c> 时才能成功，返回 true 表示本次调用真正消费掉了它。
    /// 用条件更新而不是"先查后写"，避免并发下同一个邀请码换出两台设备。
    /// </summary>
    public bool TryConsume(string codeHash, Guid deviceId, DateTimeOffset now) =>
        _database.Execute(
            "UPDATE invites SET used_by = @deviceId, used_at = @now WHERE code_hash = @codeHash AND used_at IS NULL;",
            new SqlParam("deviceId", deviceId),
            SqlParam.Timestamp("now", now),
            SqlParam.Text("codeHash", codeHash)) > 0;

    /// <summary>是否还有未被消费、未过期的管理员邀请码（决定要不要在启动时补发一个）。</summary>
    public bool HasUsableAdminInvite(DateTimeOffset now)
    {
        var row = _database.QuerySingle(
            """
            SELECT 1 AS present FROM invites
            WHERE role = @role AND used_at IS NULL AND expires_at > @now
            LIMIT 1;
            """,
            SqlParam.Text("role", DeviceRepository.RoleToText(DeviceRole.Admin)),
            SqlParam.Timestamp("now", now));

        return row is not null;
    }

    private static Invite Map(Row row) => new(
        row.GetString("code_hash") ?? string.Empty,
        DeviceRepository.RoleFromText(row.GetString("role")),
        row.GetBool("can_upload"),
        row.GetTimestamp("created_at"),
        row.GetTimestamp("expires_at"),
        string.IsNullOrEmpty(row.GetString("used_by")) ? null : row.GetGuid("used_by"),
        row.GetNullableTimestamp("used_at"));
}
