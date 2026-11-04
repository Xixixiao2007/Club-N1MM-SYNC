namespace ClubN1MM.Shared;

// API 请求/响应契约（SPEC §4）。线上字段名为 snake_case，由 ClubJson.Options 统一决定。

/// <summary>POST /api/enroll 的请求体。</summary>
public sealed record EnrollRequest(string InviteCode, string MachineName);

/// <summary>POST /api/enroll 的响应体：一次性邀请码换来的长期设备令牌（D11）。</summary>
public sealed record EnrollResponse(Guid DeviceId, string Token, DeviceRole Role, bool CanUpload);

/// <summary>组合状态里的一个包引用。</summary>
public sealed record PackageRef(Guid PackageId, string Version, string Sha256, long Size);

/// <summary>数据包内的一份成员文件：文件名 + 内容字节的 sha256（逐文件下载契约，C1）。</summary>
public sealed record PackageFileInfo(string Filename, string Sha256);

/// <summary>数据包引用；<c>Files</c> 是包内每个成员的 filename + sha256（多文件分发单元，C1）。</summary>
public sealed record DataPackageRef(Guid PackageId, string Version, string Sha256, long Size, IReadOnlyList<PackageFileInfo> Files);

/// <summary>可切换的配置包选项（D6：配置由客户端切换，无单一指针）。</summary>
public sealed record ConfigOption(Guid PackageId, string Version, string Name, string Sha256);

/// <summary>冻结状态；由服务器判定后下发（D13）。</summary>
public sealed record FreezeStatus(bool Active, DateTimeOffset? UntilUtc);

/// <summary>GET /api/state 的响应：客户端要的"当前应有的三份组合状态"。</summary>
public sealed record CompositionState(
    PackageRef? Program,
    DataPackageRef? Data,
    IReadOnlyList<ConfigOption> Configs,
    FreezeStatus? Freeze,
    bool UploadsEnabled,
    DateTimeOffset ServerTimeUtc);

/// <summary>POST /api/packages 的响应。重复内容幂等返回同一个 id（AC4）。</summary>
public sealed record UploadResponse(Guid Id, string Sha256);

/// <summary>POST /api/admin/pin 的请求体；仅 program / data 可钉（SPEC §4）。</summary>
public sealed record PinRequest(PackageKind Kind, Guid PackageId);

/// <summary>POST /api/admin/settings 的部分更新请求。</summary>
public sealed record SettingsRequest(bool? UploadsEnabled, bool? WeekendFreezeEnabled);

/// <summary>POST /api/admin/settings 的响应与现行设置。</summary>
public sealed record SettingsResponse(bool UploadsEnabled, bool WeekendFreezeEnabled);

/// <summary>POST /api/admin/invites 的请求体。</summary>
public sealed record InviteRequest(DeviceRole Role, bool CanUpload, int TtlMinutes);

/// <summary>POST /api/admin/invites 的响应：明文邀请码只在此刻出现一次。</summary>
public sealed record InviteResponse(string Code, DateTimeOffset ExpiresAt);

/// <summary>POST /api/admin/packages/{id}/state 的请求体。</summary>
public sealed record PackageStateRequest(PackageState State);

/// <summary>POST /api/admin/packages/{id}/state 的响应。</summary>
public sealed record PackageStateResponse(Guid Id, PackageState State);

/// <summary>GET /api/admin/audit 的一条记录。</summary>
public sealed record AuditItem(long Id, DateTimeOffset At, Guid? DeviceId, string Action, string Payload);
