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
}
