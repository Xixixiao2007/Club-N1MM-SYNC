using System.Text.Json;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Endpoints;

/// <summary>
/// 管理员端点（SPEC §2：切推荐版 / 设冻结 / 发邀请码 / 撤回包 —— 全部服务端判权）。
/// 本票只做 T2 需要的那些；撤设备与设备列表属 T7（见 .scratch/plans/T2.md §4）。
/// </summary>
public static class AdminEndpoints
{
    public const string PinAuditAction = "package.pin";
    public const string SettingsAuditAction = "settings.update";
    public const string InviteAuditAction = "invite.create";
    public const string PublishAuditAction = "package.publish";
    public const string ArchiveAuditAction = "package.archive";

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/admin/pin", Pin).AddEndpointFilter<RequireAdminFilter>();
        app.MapPost("/api/admin/settings", UpdateSettings).AddEndpointFilter<RequireAdminFilter>();
        app.MapPost("/api/admin/invites", CreateInvite).AddEndpointFilter<RequireAdminFilter>();
        app.MapPost("/api/admin/packages/{id:guid}/state", ChangePackageState).AddEndpointFilter<RequireAdminFilter>();
        app.MapGet("/api/admin/audit", ListAudit).AddEndpointFilter<RequireAdminFilter>();
        return app;
    }

    /// <summary>钉住推荐版（D4）。config 没有单一指针（D6），因此不接受。</summary>
    private static IResult Pin(
        HttpContext http,
        PinRequest request,
        PackageRepository packages,
        AuditRepository audit,
        TimeProvider clock)
    {
        if (request.Kind == PackageKind.Config)
        {
            return Results.BadRequest(new { error = "配置包没有单一推荐指针，由客户端自选（D6）" });
        }

        var package = packages.FindById(request.PackageId);
        if (package is null)
        {
            return Results.NotFound(new { error = "包不存在" });
        }

        if (package.Kind != request.Kind)
        {
            return Results.BadRequest(new { error = "package_id 的类型与 kind 不一致" });
        }

        if (package.State == PackageState.Archived)
        {
            return Results.Json(new { error = "已归档的包不能被钉为推荐版" }, statusCode: StatusCodes.Status409Conflict);
        }

        var now = clock.GetUtcNow();
        packages.SetPointer(request.Kind, package.Id);

        audit.Append(
            http.GetDevice().Id,
            PinAuditAction,
            JsonSerializer.Serialize(
                new { kind = request.Kind, package_id = package.Id, version = package.Version },
                ClubJson.Options),
            now);

        return Results.Ok(new { kind = request.Kind, package_id = package.Id, version = package.Version });
    }

    private static IResult UpdateSettings(
        HttpContext http,
        SettingsRequest request,
        SettingsRepository settings,
        AuditRepository audit,
        TimeProvider clock)
    {
        if (request.UploadsEnabled is { } uploadsEnabled)
        {
            settings.SetBool(SettingsRepository.UploadsEnabledKey, uploadsEnabled);
        }

        if (request.WeekendFreezeEnabled is { } weekendFreeze)
        {
            settings.SetBool(SettingsRepository.WeekendFreezeEnabledKey, weekendFreeze);
        }

        var now = clock.GetUtcNow();
        audit.Append(
            http.GetDevice().Id,
            SettingsAuditAction,
            JsonSerializer.Serialize(
                new
                {
                    uploads_enabled = request.UploadsEnabled,
                    weekend_freeze_enabled = request.WeekendFreezeEnabled,
                },
                ClubJson.Options),
            now);

        return Results.Ok(new SettingsResponse(settings.UploadsEnabled, settings.WeekendFreezeEnabled));
    }

    private static IResult CreateInvite(
        HttpContext http,
        InviteRequest request,
        InviteRepository invites,
        AuditRepository audit,
        TimeProvider clock)
    {
        if (request.TtlMinutes <= 0)
        {
            return Results.BadRequest(new { error = "ttl_minutes 必须大于 0" });
        }

        var now = clock.GetUtcNow();
        var expiresAt = now.AddMinutes(request.TtlMinutes);
        var code = TokenCodec.NewInviteCode();

        invites.Insert(TokenCodec.Hash(code), request.Role, request.CanUpload, now, expiresAt);

        audit.Append(
            http.GetDevice().Id,
            InviteAuditAction,
            JsonSerializer.Serialize(
                new { role = request.Role, can_upload = request.CanUpload, expires_at = expiresAt },
                ClubJson.Options),
            now);

        return Results.Ok(new InviteResponse(code, expiresAt));
    }

    /// <summary>发布/撤回：draft → published → archived（SPEC §4）。</summary>
    private static IResult ChangePackageState(
        Guid id,
        HttpContext http,
        PackageStateRequest request,
        PackageRepository packages,
        AuditRepository audit,
        TimeProvider clock)
    {
        var package = packages.FindById(id);
        if (package is null)
        {
            return Results.NotFound(new { error = "包不存在" });
        }

        if (package.State == request.State)
        {
            return Results.Ok(new PackageStateResponse(package.Id, package.State));
        }

        var allowed = package.State switch
        {
            PackageState.Draft => request.State == PackageState.Published,
            PackageState.Published => request.State == PackageState.Archived,
            _ => false,
        };

        if (!allowed)
        {
            return Results.Json(
                new { error = $"不允许的状态流转：{package.State} → {request.State}" },
                statusCode: StatusCodes.Status409Conflict);
        }

        packages.UpdateState(package.Id, request.State);

        audit.Append(
            http.GetDevice().Id,
            request.State == PackageState.Published ? PublishAuditAction : ArchiveAuditAction,
            JsonSerializer.Serialize(new { id = package.Id, state = request.State }, ClubJson.Options),
            clock.GetUtcNow());

        return Results.Ok(new PackageStateResponse(package.Id, request.State));
    }

    private static IResult ListAudit(int? limit, AuditRepository audit) =>
        Results.Ok(audit.List(limit ?? 100));
}
