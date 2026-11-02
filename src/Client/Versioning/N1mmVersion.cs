using System.Globalization;

namespace ClubN1MM.Client.Versioning;

/// <summary>
/// N1MM 的程序版本，按**四段数字**比较（SPEC §5.3 最后一段）。
///
/// 为什么必须自己写：版本号是 "1.0.10715" 这种形状，
/// <c>string.CompareOrdinal("1.0.10715", "1.0.9999")</c> 会给出**相反**的结论
/// （'1' &lt; '9'），而实际上 10715 &gt; 9999。用 <see cref="Version"/> 也不行：
/// 它要求至少两段且对 "1.0.10715" 这类三段串还要自己补零，行为随调用方式变化。
/// 这里固定语义：**缺段补 0，逐段按整数比**。
/// </summary>
public readonly record struct N1mmVersion(int Major, int Minor, int Build, int Revision)
    : IComparable<N1mmVersion>, IComparable
{
    /// <summary>段间可能出现的分隔符。PE 版本资源里 <c>,</c> 与 <c>.</c> 都见过。</summary>
    private static readonly char[] SegmentSeparators = ['.', ','];

    public static N1mmVersion Zero => new(0, 0, 0, 0);

    /// <summary>
    /// 解析 1–4 段的版本串（如 <c>1.0.10715</c>、<c>1.0.10715.0</c>、<c>1, 0, 11469</c>）。
    /// 缺的段补 0；超过 4 段视为非法 —— 宁可报"读不出来"，也不猜一个近似值。
    /// </summary>
    public static bool TryParse(string? text, out N1mmVersion version)
    {
        version = Zero;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Trim().Split(SegmentSeparators, StringSplitOptions.None);
        if (parts.Length is < 1 or > 4)
        {
            return false;
        }

        var segments = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i].Trim();
            if (part.Length == 0 || !IsAllAsciiDigits(part))
            {
                return false;
            }

            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out segments[i]))
            {
                return false;
            }
        }

        version = new N1mmVersion(segments[0], segments[1], segments[2], segments[3]);
        return true;
    }

    /// <summary>解析失败即抛 <see cref="FormatException"/>（不返回 <c>Zero</c> 假装成功）。</summary>
    public static N1mmVersion Parse(string text)
    {
        if (!TryParse(text, out var version))
        {
            throw new FormatException($"不是合法的 N1MM 版本串：{text ?? "<null>"}");
        }

        return version;
    }

    public int CompareTo(N1mmVersion other)
    {
        // 逐段按整数比较，顺序即语义
        var byMajor = Major.CompareTo(other.Major);
        if (byMajor != 0)
        {
            return byMajor;
        }

        var byMinor = Minor.CompareTo(other.Minor);
        if (byMinor != 0)
        {
            return byMinor;
        }

        var byBuild = Build.CompareTo(other.Build);
        return byBuild != 0 ? byBuild : Revision.CompareTo(other.Revision);
    }

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        N1mmVersion other => CompareTo(other),
        _ => throw new ArgumentException($"无法比较 {obj.GetType()}", nameof(obj)),
    };

    public static bool operator <(N1mmVersion left, N1mmVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(N1mmVersion left, N1mmVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(N1mmVersion left, N1mmVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(N1mmVersion left, N1mmVersion right) => left.CompareTo(right) >= 0;

    /// <summary>仅用于显示/日志。**不要**拿它的字符串去比较大小。</summary>
    public override string ToString()
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{Major}.{Minor}.{Build}.{Revision}");

    private static bool IsAllAsciiDigits(string text)
    {
        foreach (var c in text)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}
