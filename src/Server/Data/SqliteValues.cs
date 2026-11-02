using System.Globalization;

namespace ClubN1MM.Server.Data;

/// <summary>
/// 时间戳的**唯一**文本编码：<c>yyyy-MM-ddTHH:mm:ss.fffffffZ</c>（UTC，固定 7 位小数，按序可比）。
/// P/Invoke 与托管实现共用，保证两个实现写进同一个库里的字节完全一致。
/// </summary>
internal static class SqliteTimestamp
{
    public static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);

    public static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}

/// <summary>
/// 参数值 → SQLite 四个存储类的归一化。两个实现共用同一套规则，
/// 以免"换实现就把数值/布尔/时间戳写成另一种编码"。
/// </summary>
internal static class SqlValue
{
    public static object? Normalize(object? value) => value switch
    {
        null => null,
        string text => text,
        bool flag => flag ? 1L : 0L,
        int number => (long)number,
        long number => number,
        double number => number,
        DateTimeOffset timestamp => SqliteTimestamp.Format(timestamp),
        Guid guid => guid.ToString("D"),
        _ => throw new SqliteException($"不支持的参数类型：{value.GetType()}"),
    };
}
