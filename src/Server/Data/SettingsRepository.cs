namespace ClubN1MM.Server.Data;

/// <summary>
/// 键值开关（SPEC §3.1 Settings）。
/// </summary>
public sealed class SettingsRepository
{
    /// <summary>全局上传通道。默认开：D2 说的是"管理员**可关闭**上传通道"。</summary>
    public const string UploadsEnabledKey = "uploads_enabled";

    /// <summary>
    /// 周末自动冻结开关。**默认开**（human 2026-11-03 定：D13 的周末窗口默认生效，
    /// 管理员可显式关掉它）。判定在 T6 的 <c>ClubN1MM.Shared.Freeze.FreezeEvaluator</c> 里，
    /// 由 <c>GET /api/state</c> 消费；本仓储只负责存取这个值。
    /// </summary>
    public const string WeekendFreezeEnabledKey = "weekend_freeze_enabled";

    private readonly ISqliteEngine _database;

    public SettingsRepository(ISqliteEngine database) => _database = database;

    public bool UploadsEnabled => GetBool(UploadsEnabledKey, defaultValue: true);

    public bool WeekendFreezeEnabled => GetBool(WeekendFreezeEnabledKey, defaultValue: true);

    public bool GetBool(string key, bool defaultValue)
    {
        var row = _database.QuerySingle(
            "SELECT value FROM settings WHERE key = @key;",
            SqlParam.Text("key", key));

        return row?.GetString("value") switch
        {
            "true" or "1" => true,
            "false" or "0" => false,
            _ => defaultValue,
        };
    }

    public void SetBool(string key, bool value) =>
        _database.Execute(
            """
            INSERT INTO settings (key, value) VALUES (@key, @value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """,
            SqlParam.Text("key", key),
            SqlParam.Text("value", value ? "true" : "false"));
}
