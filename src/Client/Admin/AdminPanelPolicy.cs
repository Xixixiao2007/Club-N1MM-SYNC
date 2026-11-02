using ClubN1MM.Client.Storage;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Admin;

/// <summary>
/// 管理面板可见性的**唯一**判据（T7 AC7 的前半条：非管理员面板不可见）。
///
/// 两件事必须分清（D3 / D10）：
/// <list type="bullet">
///   <item>这里只决定"这台设备的 UI 上有没有管理入口" —— 是**减少误点**，不是权限；</item>
///   <item>真正的权限在服务端：非 admin 令牌打任何 <c>/api/admin/**</c> 一律 403（已由集成测试固定）。</item>
/// </list>
/// 因此即便有人绕过这里直接发请求，也拿不到任何管理能力。
/// </summary>
public static class AdminPanelPolicy
{
    /// <summary>只有管理员设备才显示管理面板。</summary>
    public static bool ShouldShow(DeviceRole role) => role == DeviceRole.Admin;

    /// <summary>本机尚未加入（没有设置）时一律不显示。</summary>
    public static bool ShouldShow(ClientSettings? settings) => settings is not null && ShouldShow(settings.Role);
}
