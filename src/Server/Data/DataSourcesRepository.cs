namespace ClubN1MM.Server.Data;

/// <summary>
/// 一份数据源在服务端的当前状态（T8 AC3/AC5）。
/// <list type="bullet">
///   <item><see cref="Url"/>：来源 URL（它来自配置，这里记下来是为了让"这一版是哪来的"可追溯）；</item>
///   <item><see cref="Etag"/>：上游下发的 ETag 原样保存；未启用或上游没给时用 sha256 合成强校验器；</item>
///   <item><see cref="Version"/>：从文件内容解析出的校验串版本（<c>=VER…</c> / <c>Release …</c>）；</item>
///   <item><see cref="FetchedAt"/>：最近一次**产生新版本**的抓取时间；</item>
///   <item><see cref="CheckedAt"/>：最近一次检查时间（含"未变"）。</item>
/// </list>
/// </summary>
public sealed record DataSourceRecord(
    string Name,
    string Url,
    string Etag,
    string Sha256,
    string Version,
    long Size,
    string Filename,
    DateTimeOffset? FetchedAt,
    DateTimeOffset CheckedAt);

/// <summary>
/// <c>data_sources</c> 表的存取（T8）。风格沿用现有仓储：只依赖 <see cref="ISqliteEngine"/>，表名/列名写死在这里。
/// </summary>
public sealed class DataSourcesRepository
{
    private const string Columns = "name, url, etag, sha256, version, size, filename, fetched_at, checked_at";

    private readonly ISqliteEngine _database;

    public DataSourcesRepository(ISqliteEngine database) => _database = database;

    public DataSourceRecord? Get(string name)
    {
        var row = _database.QuerySingle(
            $"SELECT {Columns} FROM data_sources WHERE name = @name;",
            SqlParam.Text("name", name));

        return row is null ? null : Map(row);
    }

    /// <summary>写入/覆盖一份数据源的当前状态（产生新版本时用）。</summary>
    public void Upsert(DataSourceRecord record) =>
        _database.Execute(
            """
            INSERT INTO data_sources (name, url, etag, sha256, version, size, filename, fetched_at, checked_at)
            VALUES (@name, @url, @etag, @sha256, @version, @size, @filename, @fetchedAt, @checkedAt)
            ON CONFLICT(name) DO UPDATE SET
                url        = excluded.url,
                etag       = excluded.etag,
                sha256     = excluded.sha256,
                version    = excluded.version,
                size       = excluded.size,
                filename   = excluded.filename,
                fetched_at = excluded.fetched_at,
                checked_at = excluded.checked_at;
            """,
            SqlParam.Text("name", record.Name),
            SqlParam.Text("url", record.Url),
            SqlParam.Text("etag", record.Etag),
            SqlParam.Text("sha256", record.Sha256),
            SqlParam.Text("version", record.Version),
            SqlParam.Int("size", record.Size),
            SqlParam.Text("filename", record.Filename),
            record.FetchedAt is null
                ? new SqlParam("fetchedAt", null)
                : SqlParam.Timestamp("fetchedAt", record.FetchedAt.Value),
            SqlParam.Timestamp("checkedAt", record.CheckedAt));

    /// <summary>
    /// 只更新"检查时间"（以及 ETag，若上游这次给了新的）：内容未变时用，**不产生新版本**（AC3）。
    /// 记录不存在时返回 <c>false</c>（正常流程不会发生：未变的前提是之前存过）。
    /// </summary>
    public bool Touch(string name, string etag, DateTimeOffset checkedAt) =>
        _database.Execute(
            "UPDATE data_sources SET checked_at = @checkedAt, etag = @etag WHERE name = @name;",
            SqlParam.Timestamp("checkedAt", checkedAt),
            SqlParam.Text("etag", etag),
            SqlParam.Text("name", name)) > 0;

    private static DataSourceRecord Map(Row row) => new(
        row.GetString("name") ?? string.Empty,
        row.GetString("url") ?? string.Empty,
        row.GetString("etag") ?? string.Empty,
        row.GetString("sha256") ?? string.Empty,
        row.GetString("version") ?? string.Empty,
        row.GetLong("size"),
        row.GetString("filename") ?? string.Empty,
        row.GetNullableTimestamp("fetched_at"),
        row.GetTimestamp("checked_at"));
}
