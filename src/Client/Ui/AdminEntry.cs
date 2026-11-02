using ClubN1MM.Client.Admin;
using ClubN1MM.Client.Storage;

namespace ClubN1MM.Client.Ui;

/// <summary>
/// 主窗体「管理」入口的**判据持有者**（T10 / Q26 选 A / D10）。
///
/// 这个类里没有任何 WinForms，也没有任何角色枚举：两个问题的答案都只向上游要 ——
/// <list type="bullet">
///   <item>要不要出现：<see cref="AdminPanelLauncher.ShouldOfferAdminEntry"/>（它再转给
///         <see cref="AdminPanelPolicy"/>，全项目唯一判据）；</item>
///   <item>点开得到什么：<see cref="AdminPanelLauncher.TryCreate"/>，<c>null</c> 即"什么窗口都不开"。</item>
/// </list>
/// UI 层因此**不可能**复制一份权限判断（AC4）：这里连 <c>DeviceRole</c> 这个词都写不出来。
///
/// 令牌不落盘明文（AC1），所以只在真要开面板时才经
/// <see cref="ClientSettingsStore.LoadDeviceToken"/> 解一次；非管理员连这一步都不做。
/// </summary>
public sealed class AdminEntry
{
    /// <summary>入口文案。AC1 的判据是"含「管理」二字"，改这里就等于改产品文案，测试会跟着盯。</summary>
    public const string EntryText = "管理";

    private readonly ClientSettings? _settings;
    private readonly Func<string?> _deviceToken;

    /// <param name="settings">本机设置；未加入时为 <c>null</c>。</param>
    /// <param name="deviceToken">取明文令牌的函数（生产传 <see cref="ClientSettingsStore.LoadDeviceToken"/>）。</param>
    public AdminEntry(ClientSettings? settings, Func<string?> deviceToken)
    {
        ArgumentNullException.ThrowIfNull(deviceToken);

        _settings = settings;
        _deviceToken = deviceToken;
    }

    /// <summary>按现有存储装配（<see cref="ClientSettings"/> 由调用方先 <c>Load</c> 出来，避免读两遍）。</summary>
    public static AdminEntry ForStore(ClientSettings? settings, ClientSettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return new AdminEntry(settings, store.LoadDeviceToken);
    }

    /// <summary>本机是否应当出现「管理」入口。判据只有 <see cref="AdminPanelPolicy"/> 一处。</summary>
    public bool IsVisible => AdminPanelLauncher.ShouldOfferAdminEntry(_settings);

    /// <summary>
    /// 构造管理面板；不可见 / 无令牌 / 地址坏了都返回 <c>null</c>（都不是本层的判断，全部来自 T7 的 launcher）。
    /// </summary>
    public AdminForm? CreatePanel()
        => IsVisible ? AdminPanelLauncher.TryCreate(_settings, _deviceToken()) : null;
}
