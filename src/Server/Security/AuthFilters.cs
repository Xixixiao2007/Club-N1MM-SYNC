using ClubN1MM.Server.Data;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Security;

/// <summary>
/// 设备认证的端点过滤器：解析 <c>Authorization: Bearer &lt;token&gt;</c>，
/// 校验通过后把设备放进 <see cref="HttpContext.Items"/>。
/// 权限一律服务端判定（D3）——客户端 UI 只是隐藏按钮。
/// </summary>
public abstract class DeviceFilterBase : IEndpointFilter
{
    internal const string DeviceItemKey = "clubn1mm.device";

    private readonly DeviceRepository _devices;
    private readonly bool _requireAdmin;

    protected DeviceFilterBase(DeviceRepository devices, bool requireAdmin)
    {
        _devices = devices;
        _requireAdmin = requireAdmin;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var token = ReadBearerToken(http.Request);
        if (token is null)
        {
            return Results.Unauthorized();
        }

        var device = _devices.FindByTokenHash(TokenCodec.Hash(token));

        // 已撤销的设备令牌视同无效（D11：删设备 = 回收权限）
        if (device is null || !device.IsActive)
        {
            return Results.Unauthorized();
        }

        if (_requireAdmin && !device.IsAdmin)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        http.Items[DeviceItemKey] = device;

        return await next(context);
    }

    private static string? ReadBearerToken(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        const string prefix = "Bearer ";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header[prefix.Length..].Trim();
        return token.Length == 0 ? null : token;
    }
}

/// <summary>任意已加入设备即可（GET /state、下载）。</summary>
public sealed class RequireDeviceFilter : DeviceFilterBase
{
    public RequireDeviceFilter(DeviceRepository devices) : base(devices, requireAdmin: false)
    {
    }
}

/// <summary>管理员专用端点：非 admin 一律 403（SPEC §2 权限矩阵）。</summary>
public sealed class RequireAdminFilter : DeviceFilterBase
{
    public RequireAdminFilter(DeviceRepository devices) : base(devices, requireAdmin: true)
    {
    }
}

public static class HttpContextDeviceExtensions
{
    /// <summary>取当前请求已认证的设备；未经认证过滤器的端点不应调用。</summary>
    public static Device GetDevice(this HttpContext http)
    {
        if (http.Items.TryGetValue(DeviceFilterBase.DeviceItemKey, out var value) && value is Device device)
        {
            return device;
        }

        throw new InvalidOperationException("当前请求没有已认证设备（端点缺少设备认证过滤器）");
    }
}
