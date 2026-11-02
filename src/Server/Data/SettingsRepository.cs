namespace ClubN1MM.Server.Data;

/// <summary>
/// 键值开关（SPEC §3.1 Settings）。
/// </summary>
public sealed class SettingsRepository
{
    /// <summary>全局上传通道。默认开：D2 说的是"管理员**可关闭**上传通道"。</summary>
    public const string UploadsEnabledKey = "uploads_enabled";

    /// <summary>
    /// 周末自动冻结开关。注意：默认值与"是否判定"都属 T6 未决项（CONTEXT.md D13 待定，
    /// SPEC §8 开放问题 3）。本票只存取该值，**不参与任何判定**。
    /// </summary>
    public const string WeekendFreezeEnabledKey = "weekend_freeze_enabled";

    private readonly SqliteDatabase _database;

    public SettingsRepository(SqliteDatabase database) => _database = database;

    public bool UploadsEnabled => GetBool(UploadsEnabledKey, defaultValue: true);

    public bool WeekendFreezeEnabled => GetBool(WeekendFreezeEnabledKey, defaultValue: false);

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
