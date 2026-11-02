using System.Globalization;

namespace ClubN1MM.Server.Data;

/// <summary>查询结果的一行；列名大小写不敏感。</summary>
public sealed class Row
{
    private readonly IReadOnlyDictionary<string, object?> _values;

    public Row(IReadOnlyDictionary<string, object?> values) => _values = values;

    public object? this[string column] => _values.TryGetValue(column, out var value) ? value : null;

    public string? GetString(string column) => this[column] as string;

    public long GetLong(string column) => this[column] switch
    {
        long value => value,
        int value => value,
        double value => (long)value,
        string value => long.Parse(value, CultureInfo.InvariantCulture),
        _ => 0,
    };

    public bool GetBool(string column) => GetLong(column) != 0;

    public DateTimeOffset GetTimestamp(string column) => this[column] switch
    {
        string text => SqliteTimestamp.Parse(text),
        long unix => DateTimeOffset.FromUnixTimeSeconds(unix),
        _ => DateTimeOffset.MinValue,
    };

    public DateTimeOffset? GetNullableTimestamp(string column) =>
        this[column] is null ? null : GetTimestamp(column);

    public Guid GetGuid(string column) =>
        this[column] is string text ? Guid.Parse(text) : Guid.Empty;
}
