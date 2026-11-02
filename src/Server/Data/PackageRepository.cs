using ClubN1MM.Shared;

namespace ClubN1MM.Server.Data;

/// <summary>一个发布单元（SPEC §3.1 Package）。字节在 BlobStore，这里只有元数据。</summary>
public sealed record Package(
    Guid Id,
    PackageKind Kind,
    string Version,
    string Sha256,
    long Size,
    string Filename,
    string? Notes,
    PackageState State,
    Guid UploadedBy,
    DateTimeOffset UploadedAt);

public sealed class PackageRepository
{
    private readonly SqliteDatabase _database;

    public PackageRepository(SqliteDatabase database) => _database = database;

    public Package Insert(
        PackageKind kind,
        string version,
        string sha256,
        long size,
        string filename,
        string? notes,
        Guid uploadedBy,
        DateTimeOffset now,
        PackageState state = PackageState.Draft)
    {
        var id = Guid.NewGuid();
        _database.Execute(
            """
            INSERT INTO packages (id, kind, version, sha256, size, filename, notes, state, uploaded_by, uploaded_at)
            VALUES (@id, @kind, @version, @sha256, @size, @filename, @notes, @state, @uploadedBy, @uploadedAt);
            """,
            new SqlParam("id", id),
            SqlParam.Text("kind", KindToText(kind)),
            SqlParam.Text("version", version),
            SqlParam.Text("sha256", sha256),
            SqlParam.Int("size", size),
            SqlParam.Text("filename", filename),
            SqlParam.Text("notes", notes),
            SqlParam.Text("state", StateToText(state)),
            new SqlParam("uploadedBy", uploadedBy),
            SqlParam.Timestamp("uploadedAt", now));

        return new Package(id, kind, version, sha256, size, filename, notes, state, uploadedBy, now);
    }

    public Package? FindById(Guid id)
    {
        var row = _database.QuerySingle(
            "SELECT * FROM packages WHERE id = @id;",
            new SqlParam("id", id));
        return row is null ? null : Map(row);
    }

    /// <summary>幂等去重的依据（AC4）：同 sha256 只保留一条。</summary>
    public Package? FindBySha256(string sha256)
    {
        var row = _database.QuerySingle(
            "SELECT * FROM packages WHERE sha256 = @sha256;",
            SqlParam.Text("sha256", sha256));
        return row is null ? null : Map(row);
    }

    public IReadOnlyList<Package> ListByKind(PackageKind kind, PackageState? state = null)
    {
        var sql = state is null
            ? "SELECT * FROM packages WHERE kind = @kind ORDER BY uploaded_at;"
            : "SELECT * FROM packages WHERE kind = @kind AND state = @state ORDER BY uploaded_at;";

        var parameters = state is null
            ? new[] { SqlParam.Text("kind", KindToText(kind)) }
            : new[] { SqlParam.Text("kind", KindToText(kind)), SqlParam.Text("state", StateToText(state.Value)) };

        return _database.Query(sql, parameters).Select(Map).ToList();
    }

    public IReadOnlyList<Package> ListAll() =>
        _database.Query("SELECT * FROM packages ORDER BY uploaded_at;").Select(Map).ToList();

    public bool UpdateState(Guid id, PackageState state) =>
        _database.Execute(
            "UPDATE packages SET state = @state WHERE id = @id;",
            SqlParam.Text("state", StateToText(state)),
            new SqlParam("id", id)) > 0;

    /// <summary>推荐指针（D4）：kind → package_id，program / data 各一个。</summary>
    public void SetPointer(PackageKind kind, Guid packageId) =>
        _database.Execute(
            """
            INSERT INTO pointers (kind, package_id) VALUES (@kind, @packageId)
            ON CONFLICT(kind) DO UPDATE SET package_id = excluded.package_id;
            """,
            SqlParam.Text("kind", KindToText(kind)),
            new SqlParam("packageId", packageId));

    public Package? GetPointer(PackageKind kind)
    {
        var row = _database.QuerySingle(
            "SELECT package_id FROM pointers WHERE kind = @kind;",
            SqlParam.Text("kind", KindToText(kind)));

        return row is null ? null : FindById(row.GetGuid("package_id"));
    }

    public static string KindToText(PackageKind kind) => kind switch
    {
        PackageKind.Program => "program",
        PackageKind.Data => "data",
        _ => "config",
    };

    public static PackageKind KindFromText(string? text) => text switch
    {
        "data" => PackageKind.Data,
        "config" => PackageKind.Config,
        _ => PackageKind.Program,
    };

    public static string StateToText(PackageState state) => state switch
    {
        PackageState.Published => "published",
        PackageState.Archived => "archived",
        _ => "draft",
    };

    public static PackageState StateFromText(string? text) => text switch
    {
        "published" => PackageState.Published,
        "archived" => PackageState.Archived,
        _ => PackageState.Draft,
    };

    private static Package Map(Row row) => new(
        row.GetGuid("id"),
        KindFromText(row.GetString("kind")),
        row.GetString("version") ?? string.Empty,
        row.GetString("sha256") ?? string.Empty,
        row.GetLong("size"),
        row.GetString("filename") ?? string.Empty,
        row.GetString("notes"),
        StateFromText(row.GetString("state")),
        row.GetGuid("uploaded_by"),
        row.GetTimestamp("uploaded_at"));
}
