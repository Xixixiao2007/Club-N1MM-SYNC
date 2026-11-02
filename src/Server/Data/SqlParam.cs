namespace ClubN1MM.Server.Data;

/// <summary>一个绑定参数：<c>@Name</c> ↔ 值。值会经 <see cref="SqlValue.Normalize"/> 归一化，两个实现编码一致。</summary>
public readonly record struct SqlParam(string Name, object? Value)
{
    public static SqlParam Text(string name, string? value) => new(name, value);

    public static SqlParam Int(string name, long value) => new(name, value);

    public static SqlParam Bool(string name, bool value) => new(name, value);

    public static SqlParam Timestamp(string name, DateTimeOffset value) => new(name, value);

    public static SqlParam Guid(string name, Guid value) => new(name, value);
}
