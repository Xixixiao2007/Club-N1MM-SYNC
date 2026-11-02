using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClubN1MM.Shared;

/// <summary>
/// 线上 JSON 约定的唯一出处：字段 snake_case、枚举 camelCase 字符串。
/// SPEC §4 的契约写的是 <c>invite_code</c> / <c>can_upload</c> / <c>server_time_utc</c> 这种形状，
/// 因此服务端与（后续的）客户端必须共用同一份设置。
/// </summary>
public static class ClubJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    public static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
