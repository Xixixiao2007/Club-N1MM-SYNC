using System.Text.Json;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Endpoints;

/// <summary>
/// 管理员端点（SPEC §2：切推荐版 / 设冻结 / 发邀请码 / 撤回包 / 设备列表与撤销 —— 全部服务端判权）。
/// T2 建了上传后的发布/钉版/邀请/审计；T7 补齐设备列表与撤销、设置与包列表回显、冻结窗口。
/// </summary>
public static class AdminEndpoints
{
    public const string PinAuditAction = "package.pin";
    public const string SettingsAuditAction = "settings.update";
    public const string InviteAuditAction = "invite.create";
    public const string PublishAuditAction = "package.publish";
    public const string ArchiveAuditAction = "package.archive";

    /// <summary>撤销单台设备（D11：删设备 = 回收该机的上传权与管理权）。</summary>
    public const string DeviceRevokeAuditAction = "device.revoke";

    /// <summary>冻结窗口整体替换（D13 / SPEC §4 <c>POST /admin/freeze</c>）。</summary>
    public const string FreezeAuditAction = "settings.freeze";

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/admin/pin", Pin).AddEndpointFilter<RequireAdminFilter>();
        app.MapPost("/api/admin/settings", UpdateSettings).AddEndpointFilter<RequireAdminFilter>();
        app.MapGet("/api/admin/settings", GetSettings).AddEndpointFilter<RequireAdminFilter>();
        app.MapPost("/api/admin/invites", CreateInvite).AddEndpointFilter<RequireAdminFilter>();
        app.MapPost("/api/admin/packages/{id:guid}/state", ChangePackageState).AddEndpointFilter<RequireAdminFilter>();
        app.MapGet("/api/admin/audit", ListAudit).AddEndpointFilter<RequireAdminFilter>();

        // T7：面板要"先看有哪些包，再挑一个发布/钉版"，因此补一个只读列表（T2 只有下载与按 id 查）
        app.MapGet("/api/admin/packages", ListPackages).AddEndpointFilter<RequireAdminFilter>();

        // T7：设备列表 + 撤销单台（DROP 该机令牌 = 收回权限，D11）
        app.MapGet("/api/admin/devices", ListDevices).AddEndpointFilter<RequireAdminFilter>();
        app.MapDelete("/api/admin/devices/{id:guid}", RevokeDevice).AddEndpointFilter<RequireAdminFilter>();

        // T7：冻结窗口。路由从这里挂出去，避免改动 ServerApp 的装配点。
        app.MapAdminFreezeEndpoints();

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

    /// <summary>回显当前开关（面板打开时要显示"现在是什么"，不能只靠上一次写入的响应）。</summary>
    private static IResult GetSettings(SettingsRepository settings) =>
        Results.Ok(new SettingsResponse(settings.UploadsEnabled, settings.WeekendFreezeEnabled));

    /// <summary>包列表，供面板挑选要发布 / 撤回 / 钉推荐版的条目。省略 kind 即全部。</summary>
    private static IResult ListPackages(string? kind, PackageRepository packages)
    {
        IEnumerable<Package> selected;
        if (string.IsNullOrWhiteSpace(kind))
        {
            selected = packages.ListAll();
        }
        else if (PackageEndpoints.TryParseKind(kind, out var parsed))
        {
            selected = packages.ListByKind(parsed);
        }
        else
        {
            return Results.BadRequest(new { error = "kind 必须是 program / data / config" });
        }

        return Results.Ok(selected.Select(ToItem).ToList());
    }

    private static IResult ListDevices(DeviceRepository devices) =>
        Results.Ok(devices.List().Select(ToItem).ToList());

    /// <summary>
    /// 撤销单台设备。撤销后该机既有令牌在 <c>RequireDeviceFilter</c>/<c>RequireAdminFilter</c>
    /// 处一律 401（不是 403：令牌已不属于任何有效设备，D11）。
    /// 重复撤销幂等（已撤销的设备再撤一次仍 200，审计里标 <c>already_revoked</c>）。
    /// </summary>
    private static IResult RevokeDevice(
        Guid id,
        HttpContext http,
        DeviceRepository devices,
        AuditRepository audit,
        TimeProvider clock)
    {
        var target = devices.List().FirstOrDefault(device => device.Id == id);
        if (target is null)
        {
            return Results.NotFound(new { error = "设备不存在" });
        }

        var now = clock.GetUtcNow();
        var revokedNow = devices.Revoke(id, now);
        var revokedAt = revokedNow ? now : target.RevokedAt;

        audit.Append(
            http.GetDevice().Id,
            DeviceRevokeAuditAction,
            JsonSerializer.Serialize(
                new
                {
                    device_id = target.Id,
                    name = target.Name,
                    role = target.Role,
                    already_revoked = !revokedNow,
                },
                ClubJson.Options),
            now);

        return Results.Ok(new DeviceRevokeResponse(target.Id, revokedAt, !revokedNow));
    }

    private static DeviceItem ToItem(Device device) => new(
        device.Id,
        device.Name,
        device.Role,
        device.CanUpload,
        device.CreatedAt,
        device.LastSeenAt,
        device.RevokedAt);

    private static PackageItem ToItem(Package package) => new(
        package.Id,
        package.Kind,
        package.Version,
        package.Sha256,
        package.Size,
        package.Filename,
        package.Notes,
        package.State,
        package.UploadedAt);
}

/// <summary>
/// 设备条目（GET /api/admin/devices）。<c>src/Shared/**</c> 本票只读，
/// 因此管理面板专用契约放在端点层；序列化仍走全局 snake_case 约定。
/// </summary>
public sealed record DeviceItem(
    Guid Id,
    string Name,
    DeviceRole Role,
    bool CanUpload,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? RevokedAt);

/// <summary>DELETE /api/admin/devices/{id} 的响应。<c>revoked_at</c> 为 null 只可能发生在目标本就不存在时。</summary>
public sealed record DeviceRevokeResponse(Guid DeviceId, DateTimeOffset? RevokedAt, bool AlreadyRevoked);

/// <summary>包条目（GET /api/admin/packages）。</summary>
public sealed record PackageItem(
    Guid Id,
    PackageKind Kind,
    string Version,
    string Sha256,
    long Size,
    string Filename,
    string? Notes,
    PackageState State,
    DateTimeOffset UploadedAt);
