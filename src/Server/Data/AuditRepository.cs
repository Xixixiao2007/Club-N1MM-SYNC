using ClubN1MM.Shared;

namespace ClubN1MM.Server.Data;

/// <summary>审计事件（SPEC §3.1 / §6：上传、发布、撤回、切推荐版、发邀请码、撤设备都要落）。</summary>
public sealed class AuditRepository
{
    private readonly SqliteDatabase _database;

    public AuditRepository(SqliteDatabase database) => _database = database;

    public void Append(Guid? deviceId, string action, string payload, DateTimeOffset now) =>
        _database.Execute(
            "INSERT INTO audit_events (at, device_id, action, payload) VALUES (@at, @deviceId, @action, @payload);",
            SqlParam.Timestamp("at", now),
            deviceId is null ? new SqlParam("deviceId", null) : new SqlParam("deviceId", deviceId.Value),
            SqlParam.Text("action", action),
            SqlParam.Text("payload", payload));

    public IReadOnlyList<AuditItem> List(int limit)
    {
        var take = limit <= 0 ? 100 : Math.Min(limit, 1000);
        return _database
            .Query("SELECT id, at, device_id, action, payload FROM audit_events ORDER BY id DESC LIMIT @take;",
                SqlParam.Int("take", take))
            .Select(row => new AuditItem(
                row.GetLong("id"),
                row.GetTimestamp("at"),
                string.IsNullOrEmpty(row.GetString("device_id")) ? null : row.GetGuid("device_id"),
                row.GetString("action") ?? string.Empty,
                row.GetString("payload") ?? string.Empty))
            .ToList();
    }

    public int Count()
    {
        var row = _database.QuerySingle("SELECT COUNT(*) AS total FROM audit_events;");
        return (int)(row?.GetLong("total") ?? 0);
    }
}
