using ClubN1MM.Client.Api;
using ClubN1MM.Client.Storage;

namespace ClubN1MM.Client.Admin;

/// <summary>
/// 管理面板的入口（T7 AC7 的"面板不可见"落地处）。
///
/// 调用方（客户端主窗体/托盘菜单，属 T4/T5 的写作用域）只需要：
/// <code>
/// var panel = AdminPanelLauncher.TryCreate(settings, deviceToken);
/// if (panel is not null) { /* 显示"管理"入口 */ }
/// </code>
/// 返回 null 即"这台设备不该看到管理入口"，调用方不必自己判角色 ——
/// 判据只有 <see cref="AdminPanelPolicy"/> 一处，避免"某个菜单漏判"。
/// </summary>
public static class AdminPanelLauncher
{
    /// <summary>本机是否应当出现管理入口（不构造窗口，供菜单启用/隐藏判断）。</summary>
    public static bool ShouldOfferAdminEntry(ClientSettings? settings) =>
        AdminPanelPolicy.ShouldShow(settings);

    /// <summary>
    /// 构造管理面板；非管理员（或本机尚未加入 / 没有明文令牌）返回 <c>null</c>。
    /// 令牌不落盘明文，调用方从 <see cref="ClientSettingsStore.LoadDeviceToken"/> 解出来再传进来。
    /// </summary>
    public static AdminForm? TryCreate(ClientSettings? settings, string? deviceToken)
    {
        if (settings is null || string.IsNullOrWhiteSpace(deviceToken))
        {
            return null;
        }

        if (!AdminPanelPolicy.ShouldShow(settings.Role))
        {
            return null;
        }

        Uri baseAddress;
        try
        {
            baseAddress = ApiClient.ParseBaseAddress(settings.ServerUrl);
        }
        catch (ArgumentException)
        {
            // 本机配置里的地址坏了：这是"配置要修"，不是"该显示面板"，返回 null 让上层走首次运行/修复流程
            return null;
        }

        return new AdminForm(new AdminApiClient(baseAddress, deviceToken), settings.Role);
    }
}
