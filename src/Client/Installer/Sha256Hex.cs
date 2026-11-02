using System.Security.Cryptography;

namespace ClubN1MM.Client.Installer;

/// <summary>
/// sha256 十六进制的唯一出处（AC2 的校验、缓存文件名、与服务器声明比对都走这里）。
///
/// 为什么单独成类：这份哈希在**三个**地方被当成标识用（服务器声明、缓存文件名、下载后实测），
/// 任何一处的大小写/空白处理不一致，都会造出"文件在、但永远校验不过"的死角。
/// 因此规范化只有 <see cref="Normalize"/> 一条，比较只有 <see cref="Matches"/> 一条。
/// </summary>
public static class Sha256Hex
{
    /// <summary>十六进制 sha256 的字符数。</summary>
    public const int Length = 64;

    /// <summary>
    /// 是不是一个合法的 64 位十六进制串。
    ///
    /// 这不只是"格式好看"：这个字符串会被拼进缓存文件名（SPEC §5.5 的 <c>&lt;sha256&gt;.exe</c>），
    /// 服务器下发的值若含 <c>..</c> 或路径分隔符，就会把文件写到缓存目录之外 —— 所以先拒绝形状，再拼路径。
    /// </summary>
    public static bool IsWellFormed(string? text)
    {
        if (text is null || text.Length != Length)
        {
            return false;
        }

        foreach (var c in text)
        {
            var isHex = c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>规范化：去空白 + 小写。调用前必须已通过 <see cref="IsWellFormed"/>。</summary>
    public static string Normalize(string text) => text.Trim().ToLowerInvariant();

    /// <summary>两个 sha256 是否指同一份内容（大小写无关，不做"前缀比较"这种宽松匹配）。</summary>
    public static bool Matches(string expected, string actual)
        => IsWellFormed(expected)
           && IsWellFormed(actual)
           && string.Equals(Normalize(expected), Normalize(actual), StringComparison.Ordinal);

    /// <summary>算文件的 sha256（十六进制小写）。文件不存在由调用方先判。</summary>
    public static string OfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return ToHex(SHA256.HashData(stream));
    }

    public static string ToHex(byte[] digest) => Convert.ToHexString(digest).ToLowerInvariant();
}
