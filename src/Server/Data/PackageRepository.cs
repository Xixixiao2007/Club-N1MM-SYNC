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

/// <summary>包内的一份文件（<c>package_files</c> 表）。多文件分发单元（数据包）用它记住清单。</summary>
public sealed record PackageFile(string Filename, string Sha256);

public sealed class PackageRepository
{
    /// <summary>
    /// **服务端自身**的上传者身份（T11 AC3）。服务端自抓的数据包没有真实设备，
    /// 而 <c>packages.uploaded_by</c> 是 NOT NULL：
    /// <list type="number">
    ///   <item>不用 <see cref="Guid.Empty"/> —— 那会把「没有身份」伪装成一个合法 id，污染 packages 语义（T8 证据 §6.2）；</item>
    ///   <item>不建 <c>devices</c> 行 —— 那会让 <c>GET /api/admin/devices</c> 多出一台幽灵设备，
    ///         还会造出一个「管理员能撤销、撤销却不生效」的死控件；</item>
    ///   <item>不放宽 NOT NULL —— <c>Schema</c> 只有 <c>CREATE TABLE IF NOT EXISTS</c>，
    ///         既有库不会自动迁移，改约束会与线上库不一致。</item>
    /// </list>
    /// 因此用一个明显人工的固定值：全 1 段，读一眼就知道不是真设备。
    /// 现状全仓没有一处把 <c>uploaded_by</c> 反解回 devices（无外键、无 join、面板不回显），代价为零。
    /// </summary>
    public static readonly Guid SystemUploaderId = Guid.Parse("11111111-1111-4111-8111-111111111111");

    private readonly ISqliteEngine _database;

    public PackageRepository(ISqliteEngine database) => _database = database;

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

    /// <summary>
    /// 插入一条包**并**写下它的文件清单（同一事务：不允许出现"包在、清单缺"的中间态）。
    /// 数据包（多文件分发单元）走这条路径。
    ///
    /// <para><b>T14 C5：同 <c>sha256</c> 的第二次落行不再 500。</b>
    /// 调用方（<see cref="DataPackageService.RecordDistribution"/>）是「先 <see cref="FindBySha256"/>、
    /// 没有再插」两段，两段各自原子但**合起来不是**：两个并发刷新都能在"查"时看到空，
    /// 后到的那个 INSERT 撞 <c>packages.sha256</c> 的 UNIQUE → 线上 500。
    /// 所以这里把"落行"本身做成冲突即复用：<c>INSERT … ON CONFLICT(sha256) DO NOTHING</c>，
    /// 受影响行数为 0 时**回读**已存在的那一行并原样返回（用它自己的 id / version / notes / uploaded_at / state，
    /// 清单也不改写 —— 清单描述的是被落下的那一代）。
    /// 于是"返回同一个 id"是靠回读保证的，不是靠"第二次被吞掉"。</para>
    ///
    /// <para>为什么不用 <c>INSERT OR IGNORE</c>：它会把任何约束冲突（含将来新增的 CHECK）都吞成 0 行，
    /// 拿它当"重复"的判据太宽；<c>ON CONFLICT(sha256)</c> 只指定这一个唯一键，判据与语义一一对应。</para>
    /// </summary>
    public Package InsertWithFiles(
        PackageKind kind,
        string version,
        string sha256,
        long size,
        string filename,
        string? notes,
        IReadOnlyList<PackageFile> files,
        Guid uploadedBy,
        DateTimeOffset now,
        PackageState state = PackageState.Draft)
    {
        Package? result = null;

        _database.WithTransaction(() =>
        {
            var id = Guid.NewGuid();
            var inserted = _database.Execute(
                """
                INSERT INTO packages (id, kind, version, sha256, size, filename, notes, state, uploaded_by, uploaded_at)
                VALUES (@id, @kind, @version, @sha256, @size, @filename, @notes, @state, @uploadedBy, @uploadedAt)
                ON CONFLICT(sha256) DO NOTHING;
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

            if (inserted > 0)
            {
                // 本条是第一个落行的：清单由它写
                SetFiles(id, files);
                result = new Package(id, kind, version, sha256, size, filename, notes, state, uploadedBy, now);
                return;
            }

            // 冲突 = 这一代已经被别人落了：复用那一行（同一事务内回读，看到的就是别人提交后的结果）
            result = FindBySha256(sha256)
                     ?? throw new SqliteException(
                         $"packages.sha256={sha256} 的插入被冲突忽略，但回读不到该行：库与索引不一致，拒绝编造一个包");
        });

        return result!;
    }

    /// <summary>写入/覆盖一个包的文件清单（按 <c>package_id, filename</c> 幂等）。</summary>
    public void SetFiles(Guid packageId, IReadOnlyList<PackageFile> files)
    {
        foreach (var file in files)
        {
            _database.Execute(
                """
                INSERT INTO package_files (package_id, filename, sha256)
                VALUES (@packageId, @filename, @sha256)
                ON CONFLICT(package_id, filename) DO UPDATE SET sha256 = excluded.sha256;
                """,
                new SqlParam("packageId", packageId),
                SqlParam.Text("filename", file.Filename),
                SqlParam.Text("sha256", file.Sha256));
        }
    }

    /// <summary>读一个包的文件清单（按 filename 稳定排序，供 <c>state.files[]</c> 用）。</summary>
    public IReadOnlyList<PackageFile> ListFiles(Guid packageId) =>
        _database.Query(
                "SELECT filename, sha256 FROM package_files WHERE package_id = @packageId ORDER BY filename;",
                new SqlParam("packageId", packageId))
            .Select(row => new PackageFile(row.GetString("filename") ?? string.Empty, row.GetString("sha256") ?? string.Empty))
            .ToList();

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
