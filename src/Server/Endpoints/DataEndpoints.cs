using System.Text.Json;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Endpoints;

/// <summary>
/// <c>POST /api/admin/data/refresh</c> 的请求体（T11 AC2）。
/// <c>files</c> 省略或为空 = 两份都查；元素只接受 <c>cty</c> / <c>scp</c>（大小写不敏感）。
/// </summary>
public sealed record DataRefreshRequest(IReadOnlyList<string>? Files);

/// <summary>一份数据源的检查结果。<c>status</c> 词表见 <see cref="DataPackageService.StatusToText"/>。</summary>
public sealed record DataRefreshFileItem(
    string Name,
    string Filename,
    string Status,
    string? Version,
    string? Sha256,
    string Reason);

/// <summary>
/// 一次刷新的总体结果：逐份结果 + 本次涉及的 <c>kind=data</c> 包（没有新内容 / 单元不完整时为 <c>null</c>）。
/// </summary>
public sealed record DataRefreshResponse(
    IReadOnlyList<DataRefreshFileItem> Results,
    Guid? PackageId,
    bool PackageCreated);

/// <summary>
/// 数据包的管理员触发端点（T11 AC2）。**只有管理员**能调（成员 403、无令牌 401，
/// 与 SPEC §2 权限矩阵一致）；定时检查属另一票，不在本端点里做。
///
/// <para>这个端点只负责 `抓取 → 落 <c>data_sources</c>/审计/（有新内容时）<c>packages</c> 行`；
/// 它**从不**动推荐指针 —— pin 是管理员的显式动作（AC5）。</para>
/// </summary>
public static class DataEndpoints
{
    /// <summary>审计动作名：每次管理员触发刷新一条（逐份的抓取细节仍在 <c>data.fetch</c> 里）。</summary>
    public const string RefreshAuditAction = "data.refresh";

    public const string RefreshPath = "/api/admin/data/refresh";

    public static IEndpointRouteBuilder MapDataEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(RefreshPath, Refresh).AddEndpointFilter<RequireAdminFilter>();
        return app;
    }

    private static async Task<IResult> Refresh(
        HttpContext http,
        DataRefreshRequest? request,
        DataPackageService data,
        ServerOptions options,
        AuditRepository audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!TrySelect(request?.Files, out var selection, out var error))
        {
            return Results.BadRequest(new { error });
        }

        var items = new List<DataRefreshFileItem>(selection.Count);
        Guid? packageId = null;
        var packageCreated = false;

        foreach (var file in selection)
        {
            var result = await data.RefreshAsync(file, cancellationToken);
            var spec = DataFileCatalog.For(file, options);

            items.Add(new DataRefreshFileItem(
                spec.Name,
                spec.Filename,
                DataPackageService.StatusToText(result.Status),
                result.Version,
                result.Sha256,
                result.Reason));

            packageId ??= result.DataPackageId;
            packageCreated |= result.DataPackageCreated;
        }

        audit.Append(
            http.GetDevice().Id,
            RefreshAuditAction,
            JsonSerializer.Serialize(
                new
                {
                    files = items.Select(item => new { name = item.Name, status = item.Status }),
                    package_id = packageId,
                    package_created = packageCreated,
                },
                ClubJson.Options),
            clock.GetUtcNow());

        return Results.Ok(new DataRefreshResponse(items, packageId, packageCreated));
    }

    /// <summary>
    /// 把 body 里的名字翻成固定顺序（<see cref="DataFileCatalog.All"/> 的顺序）的数据源集合。
    /// 省略/空 = 全部；出现未知名字直接 400（不静默忽略：静默忽略会让运维以为查过了）。
    /// </summary>
    private static bool TrySelect(IReadOnlyList<string>? requested, out List<DataFile> selection, out string? error)
    {
        error = null;

        if (requested is null || requested.Count == 0)
        {
            selection = DataFileCatalog.All.ToList();
            return true;
        }

        var wanted = new HashSet<DataFile>();
        foreach (var name in requested)
        {
            switch (name?.Trim().ToLowerInvariant())
            {
                case "cty":
                    wanted.Add(DataFile.Cty);
                    break;
                case "scp":
                    wanted.Add(DataFile.Scp);
                    break;
                default:
                    selection = new List<DataFile>();
                    error = "files 只能包含 cty / scp（省略即两份都查）";
                    return false;
            }
        }

        // 固定按 catalog 顺序执行，避免调用方的数组顺序决定结果顺序
        selection = DataFileCatalog.All.Where(wanted.Contains).ToList();
        return true;
    }
}
