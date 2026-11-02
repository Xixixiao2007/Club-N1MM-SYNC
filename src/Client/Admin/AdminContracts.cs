using ClubN1MM.Shared;

namespace ClubN1MM.Client.Admin;

// 管理面板专用的线上契约（设备列表 / 冻结窗口 / 包列表）。
//
// 为什么不放 src/Shared：T7 的写作用域把 Shared 设为只读（它属 T2 的既有契约面）。
// 这些记录与服务端 src/Server/Endpoints/Admin*.cs 里的同名 DTO 字段一一对应，
// 序列化仍走 ClubJson.Options（snake_case + camelCase 枚举），因此两边读同一份 JSON。

/// <summary>一台设备（GET /api/admin/devices 的一条）。</summary>
public sealed record AdminDevice(
    Guid Id,
    string Name,
    DeviceRole Role,
    bool CanUpload,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? RevokedAt)
{
    public bool IsActive => RevokedAt is null;
}

/// <summary>DELETE /api/admin/devices/{id} 的响应。</summary>
public sealed record AdminDeviceRevoke(Guid DeviceId, DateTimeOffset? RevokedAt, bool AlreadyRevoked);

/// <summary>一个包（GET /api/admin/packages 的一条）。</summary>
public sealed record AdminPackage(
    Guid Id,
    PackageKind Kind,
    string Version,
    string Sha256,
    long Size,
    string Filename,
    string? Notes,
    PackageState State,
    DateTimeOffset UploadedAt);

/// <summary>POST /api/admin/pin 的响应：服务端回 <c>{kind, package_id, version}</c>（不是 PackageStateResponse）。</summary>
public sealed record AdminPinResult(PackageKind Kind, Guid PackageId, string Version);

/// <summary>一个冻结窗口（本地时区在 UI 里转换，线上永远是 UTC，D13）。</summary>
public sealed record AdminFreezeWindow(DateTimeOffset StartUtc, DateTimeOffset EndUtc);

/// <summary>POST /api/admin/freeze 的请求体：整体替换（SPEC §4）。</summary>
public sealed record AdminFreezeWindowsRequest(IReadOnlyList<AdminFreezeWindow> Windows);

/// <summary>GET/POST /api/admin/freeze 的响应。</summary>
public sealed record AdminFreezeWindows(IReadOnlyList<AdminFreezeWindow> Windows);
