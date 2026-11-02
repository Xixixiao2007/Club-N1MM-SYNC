using System.Text.Json;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Endpoints;

/// <summary>一个冻结窗口（SPEC §3.1 FreezeWindow：<c>start_utc, end_utc</c>）。</summary>
public sealed record FreezeWindowItem(DateTimeOffset StartUtc, DateTimeOffset EndUtc);

/// <summary>
/// <c>POST /api/admin/freeze</c> 的请求体：整体替换（SPEC §4）。
/// 省略 <c>windows</c> 等价于清空全部窗口。
/// </summary>
public sealed record FreezeWindowsRequest(IReadOnlyList<FreezeWindowItem>? Windows);

/// <summary><c>GET/POST /api/admin/freeze</c> 的响应：当前生效的窗口集合（按 start_utc 排序）。</summary>
public sealed record FreezeWindowsResponse(IReadOnlyList<FreezeWindowItem> Windows);

/// <summary>
/// 冻结窗口的存取。
///
/// **落点说明（写进 .scratch/evidence/T7.md）**：表 <c>freeze_windows</c> 在 T2 的
/// <see cref="Schema"/> 里就已建好，但 Data 层没有对应仓储（<see cref="SettingsRepository"/>
/// 只有 bool 键值）；T7 的写作用域把 <c>src/Server/Data/**</c> 与 <c>src/Shared/**</c> 都设为只读，
/// 因此按 lead 的指示"在 Endpoints 层用现有能力"——只用 <see cref="ISqliteEngine"/> 操作
/// **已存在的**表：不建表、不改 Schema、不新增迁移。
/// </summary>
public sealed class AdminFreezeWindowStore
{
    private const string SelectSql = "SELECT start_utc, end_utc FROM freeze_windows ORDER BY start_utc;";
    private const string DeleteSql = "DELETE FROM freeze_windows;";
    private const string InsertSql = "INSERT INTO freeze_windows (start_utc, end_utc) VALUES (@startUtc, @endUtc);";

    private readonly ISqliteEngine _database;

    public AdminFreezeWindowStore(ISqliteEngine database) => _database = database;

    public IReadOnlyList<FreezeWindowItem> List() =>
        _database.Query(SelectSql)
            .Select(row => new FreezeWindowItem(row.GetTimestamp("start_utc"), row.GetTimestamp("end_utc")))
            .ToList();

    /// <summary>整体替换。放在一个事务里：中途失败不留半套窗口（"整体替换"的语义）。</summary>
    public void Replace(IReadOnlyList<FreezeWindowItem> windows) =>
        _database.WithTransaction(() =>
        {
            _database.Execute(DeleteSql);
            foreach (var window in windows)
            {
                _database.Execute(
                    InsertSql,
                    SqlParam.Timestamp("startUtc", window.StartUtc),
                    SqlParam.Timestamp("endUtc", window.EndUtc));
            }
        });
}

/// <summary>
/// 冻结窗口端点（D13 / SPEC §4）。判定本身属 T6（周末窗口、区间到期），
/// 本票只负责把管理员设的窗口**存下来**并原样回显，不替 T6 决定"现在冻不冻"。
/// </summary>
public static class AdminFreezeEndpoints
{
    public static IEndpointRouteBuilder MapAdminFreezeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/admin/freeze", Get).AddEndpointFilter<RequireAdminFilter>();
        app.MapPost("/api/admin/freeze", Replace).AddEndpointFilter<RequireAdminFilter>();
        return app;
    }

    private static IResult Get(ISqliteEngine database) =>
        Results.Ok(new FreezeWindowsResponse(new AdminFreezeWindowStore(database).List()));

    private static IResult Replace(
        HttpContext http,
        FreezeWindowsRequest request,
        ISqliteEngine database,
        AuditRepository audit,
        TimeProvider clock)
    {
        var windows = request.Windows ?? Array.Empty<FreezeWindowItem>();

        foreach (var window in windows)
        {
            if (window.EndUtc <= window.StartUtc)
            {
                return Results.BadRequest(new { error = "冻结窗口的 end_utc 必须晚于 start_utc" });
            }
        }

        var normalized = windows.OrderBy(window => window.StartUtc).ToList();

        new AdminFreezeWindowStore(database).Replace(normalized);

        // 每步落审计（AC）：谁、什么时候、把窗口改成了什么
        audit.Append(
            http.GetDevice().Id,
            AdminEndpoints.FreezeAuditAction,
            JsonSerializer.Serialize(new { windows = normalized }, ClubJson.Options),
            clock.GetUtcNow());

        return Results.Ok(new FreezeWindowsResponse(normalized));
    }
}
