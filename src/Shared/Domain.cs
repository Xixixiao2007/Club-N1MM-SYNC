namespace ClubN1MM.Shared;

/// <summary>发布单元的类型（D16：程序包 / 数据包 / 配置包 三类独立）。</summary>
public enum PackageKind
{
    Program,
    Data,
    Config,
}

/// <summary>设备角色。权限一律由服务端判定（D3）。</summary>
public enum DeviceRole
{
    Member,
    Admin,
}

/// <summary>包的生命周期状态：draft → published → archived（SPEC §4）。</summary>
public enum PackageState
{
    Draft,
    Published,
    Archived,
}
