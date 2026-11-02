using ClubN1MM.Shared;

namespace ClubN1MM.Server.Data;

/// <summary>一台已加入的机器（SPEC §3.1 Device）。</summary>
public sealed record Device(
    Guid Id,
    string Name,
    DeviceRole Role,
    bool CanUpload,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? RevokedAt)
{
    public bool IsAdmin => Role == DeviceRole.Admin;

    public bool IsActive => RevokedAt is null;
}

public sealed class DeviceRepository
{
    public const string Table = "devices";

    private readonly SqliteDatabase _database;

    public DeviceRepository(SqliteDatabase database) => _database = database;

    public Device Insert(string name, DeviceRole role, bool canUpload, string tokenHash, DateTimeOffset now)
    {
        var id = Guid.NewGuid();
        _database.Execute(
            """
            INSERT INTO devices (id, name, role, can_upload, token_hash, created_at, last_seen_at, revoked_at)
            VALUES (@id, @name, @role, @canUpload, @tokenHash, @createdAt, NULL, NULL);
            """,
            new SqlParam("id", id),
            SqlParam.Text("name", name),
            SqlParam.Text("role", RoleToText(role)),
            SqlParam.Bool("canUpload", canUpload),
            SqlParam.Text("tokenHash", tokenHash),
            SqlParam.Timestamp("createdAt", now));

        return new Device(id, name, role, canUpload, now, null, null);
    }

    public Device? FindByTokenHash(string tokenHash)
    {
        var row = _database.QuerySingle(
            "SELECT id, name, role, can_upload, created_at, last_seen_at, revoked_at FROM devices WHERE token_hash = @tokenHash;",
            SqlParam.Text("tokenHash", tokenHash));

        return row is null ? null : Map(row);
    }

    public IReadOnlyList<Device> List() =>
        _database.Query("SELECT id, name, role, can_upload, created_at, last_seen_at, revoked_at FROM devices ORDER BY created_at;")
            .Select(Map)
            .ToList();

    public void Touch(Guid id, DateTimeOffset now) =>
        _database.Execute(
            "UPDATE devices SET last_seen_at = @now WHERE id = @id;",
            SqlParam.Timestamp("now", now),
            new SqlParam("id", id));

    public bool AnyAdminExists() =>
        _database.QuerySingle(
            "SELECT 1 AS present FROM devices WHERE role = @role LIMIT 1;",
            SqlParam.Text("role", RoleToText(DeviceRole.Admin))) is not null;

    public bool Revoke(Guid id, DateTimeOffset now) =>
        _database.Execute(
            "UPDATE devices SET revoked_at = @now WHERE id = @id AND revoked_at IS NULL;",
            SqlParam.Timestamp("now", now),
            new SqlParam("id", id)) > 0;

    public static string RoleToText(DeviceRole role) => role switch
    {
        DeviceRole.Admin => "admin",
        _ => "member",
    };

    public static DeviceRole RoleFromText(string? text) => text == "admin" ? DeviceRole.Admin : DeviceRole.Member;

    private static Device Map(Row row) => new(
        row.GetGuid("id"),
        row.GetString("name") ?? string.Empty,
        RoleFromText(row.GetString("role")),
        row.GetBool("can_upload"),
        row.GetTimestamp("created_at"),
        row.GetNullableTimestamp("last_seen_at"),
        row.GetNullableTimestamp("revoked_at"));
}
