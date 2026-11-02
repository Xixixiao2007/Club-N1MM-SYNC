using System.Text.Json;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Endpoints;

/// <summary>
/// <c>POST /api/enroll</c>：一次性邀请码换长期设备令牌（D11）。
/// 邀请码一次性消费靠条件更新保证，并发下不会换出两台设备。
/// </summary>
public static class EnrollEndpoints
{
    public const string AuditAction = "device.enroll";

    /// <summary>事务内发现邀请码已被别人消费掉时用的信号。</summary>
    private sealed class InviteAlreadyConsumedException : Exception
    {
    }

    public static IEndpointRouteBuilder MapEnrollEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/enroll", Handle).AllowAnonymous();
        return app;
    }

    private static IResult Handle(
        EnrollRequest request,
        InviteRepository invites,
        DeviceRepository devices,
        AuditRepository audit,
        SqliteDatabase database,
        TimeProvider clock)
    {
        if (string.IsNullOrWhiteSpace(request.InviteCode))
        {
            return Results.BadRequest(new { error = "invite_code 不能为空" });
        }

        if (string.IsNullOrWhiteSpace(request.MachineName))
        {
            return Results.BadRequest(new { error = "machine_name 不能为空" });
        }

        var now = clock.GetUtcNow();
        var codeHash = TokenCodec.Hash(request.InviteCode.Trim());
        var invite = invites.Find(codeHash);
        if (invite is null)
        {
            return Results.Json(new { error = "邀请码无效" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        if (invite.IsUsed)
        {
            return Results.Json(new { error = "邀请码已被使用" }, statusCode: StatusCodes.Status409Conflict);
        }

        if (invite.IsExpiredAt(now))
        {
            return Results.Json(new { error = "邀请码已过期" }, statusCode: StatusCodes.Status409Conflict);
        }

        var token = TokenCodec.NewDeviceToken();
        var machineName = request.MachineName.Trim();
        Device? created = null;

        try
        {
            database.WithTransaction(() =>
            {
                created = devices.Insert(
                    machineName,
                    invite.Role,
                    invite.CanUpload,
                    TokenCodec.Hash(token),
                    now);

                if (!invites.TryConsume(codeHash, created.Id, now))
                {
                    // 另一个请求抢先把这张邀请码用掉了 → 整笔回滚
                    throw new InviteAlreadyConsumedException();
                }

                var payload = JsonSerializer.Serialize(
                    new { machine_name = machineName, role = invite.Role, can_upload = invite.CanUpload },
                    ClubJson.Options);

                audit.Append(created.Id, AuditAction, payload, now);
            });
        }
        catch (InviteAlreadyConsumedException)
        {
            return Results.Json(new { error = "邀请码已被使用" }, statusCode: StatusCodes.Status409Conflict);
        }

        var device = created!;
        return Results.Ok(new EnrollResponse(device.Id, token, device.Role, device.CanUpload));
    }
}
