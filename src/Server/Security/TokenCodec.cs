using System.Security.Cryptography;
using System.Text;

namespace ClubN1MM.Server.Security;

/// <summary>
/// 令牌与邀请码的生成/散列。
/// 明文只在签发那一刻出现一次，库里只存 sha256（D11：设备令牌 / 一次性邀请码）。
/// </summary>
public static class TokenCodec
{
    /// <summary>邀请码字母表：去掉 0/O/1/I 之类易读错的字符，便于人工输入。</summary>
    private const string InviteAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>32 字节随机 → base64url（设备令牌）。</summary>
    public static string NewDeviceToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Base64UrlEncode(bytes);
    }

    /// <summary>生成人类可读的一次性邀请码，形如 <c>ABCDE-FGHJK-MNPQR-STUVW</c>。</summary>
    public static string NewInviteCode()
    {
        var chars = new char[20];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = InviteAlphabet[RandomNumberGenerator.GetInt32(InviteAlphabet.Length)];
        }

        return string.Join(
            '-',
            new string(chars, 0, 5),
            new string(chars, 5, 5),
            new string(chars, 10, 5),
            new string(chars, 15, 5));
    }

    /// <summary>参数一律存散列：库里拿不到可复用的凭据。</summary>
    public static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
