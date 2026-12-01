using ClubN1MM.Shared;

namespace ClubN1MM.Client.Storage;

/// <summary>
/// <c>%LOCALAPPDATA%\ClubN1MM\settings.json</c> 的内容（SPEC §5.2 第 3 步）。
///
/// 字段名与 API 走同一条 JSON 约定（<c>ClubJson</c> = snake_case + camelCase 枚举），
/// 项目里只保留一套 JSON 风格，避免"接口是蛇形、本地文件是驼峰"的认知切换成本。
///
/// 注意：<see cref="TokenProtectedBase64"/> 是 DPAPI 密文的 base64，**不是**令牌本身。
/// 明文令牌只存在于内存与本类的一次调用参数里，不落盘（AC1）。
/// </summary>
public sealed record ClientSettings
{
    public string ServerUrl { get; init; } = string.Empty;

    public Guid DeviceId { get; init; }

    public DeviceRole Role { get; init; } = DeviceRole.Member;

    public bool CanUpload { get; init; }

    public string TokenProtectedBase64 { get; init; } = string.Empty;

    /// <summary>
    /// C14 AC3：本机**选中的配置包** id（可空 —— 空 = 还没人选过）。
    ///
    /// <para>落盘名是 <c>selected_config_package_id</c>（<see cref="ClubJson"/> 的 snake_case）。</para>
    ///
    /// <para><b>为什么是 <see cref="Guid"/>? 而不是字符串</b>：<c>/api/state</c> 的
    /// <c>configs[].package_id</c> 就是 Guid，比较用 Ordinal 相等即可；畸形值让反序列化直接落进
    /// 既有的「配置损坏」分支（<c>LoadWithStatus</c>），而不是变成"看起来像一次选择、其实永远匹配不上"
    /// 的字符串 —— 后者在成员机上会表现成"配置永远不生效，却没有任何报错"。</para>
    ///
    /// <para>生产端目前<b>没有写入方</b>：切换配置的主窗下拉是 C15（D22）。在那之前本字段一直是 null，
    /// 配置步因此稳定落在 <c>config: skipped(no-selection)</c> —— 这是本票的预期形状，不是缺陷。</para>
    /// </summary>
    public Guid? SelectedConfigPackageId { get; init; }
}
