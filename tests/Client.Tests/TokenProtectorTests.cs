using System.Text;
using ClubN1MM.Client.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// AC1 的加密部分：令牌必须用 **DPAPI(CurrentUser)** 加密，磁盘上读不出明文。
///
/// 实现是 P/Invoke <c>crypt32.dll</c> 的 <c>CryptProtectData</c>/<c>CryptUnprotectData</c>
/// （离线拿不到 System.Security.Cryptography.ProtectedData 包），
/// 标志固定 <c>CRYPTPROTECT_UI_FORBIDDEN</c> 且**不带</c> <c>CRYPTPROTECT_LOCAL_MACHINE</c>
/// —— 后者会把保护范围放大到整台机器，与 D11「令牌绑定一台机器的当前用户」不符。
/// </summary>
[TestClass]
public sealed class TokenProtectorTests
{
    private const string SampleToken = "tok_3fZk9Qm2Vb7Lx4Rt8Ns6Hy1Jd5Pc0Ae";

    /// <summary>生产实现本体：无状态，一个实例测到底（不给测试开后门 API）。</summary>
    private static readonly DpapiTokenProtector Protector = new();

    [TestMethod]
    public void AC1_protected_bytes_do_not_contain_the_plaintext_token()
    {
        var plaintext = Encoding.UTF8.GetBytes(SampleToken);

        var blob = Protector.Protect(plaintext);

        Assert.IsTrue(blob.Length > plaintext.Length, "DPAPI 输出应比明文长（含头部与校验）");
        Assert.IsFalse(
            ContainsSubsequence(blob, plaintext),
            "密文中出现明文 → 加密没生效");
        Assert.IsFalse(
            Encoding.UTF8.GetString(blob).Contains(SampleToken, StringComparison.Ordinal),
            "密文按 UTF8 解码后仍含令牌明文 → 加密没生效");
    }

    [TestMethod]
    public void AC1_protect_then_unprotect_roundtrips()
    {
        var plaintext = Encoding.UTF8.GetBytes(SampleToken);

        var blob = Protector.Protect(plaintext);
        var recovered = Protector.Unprotect(blob);

        Assert.AreEqual(SampleToken, Encoding.UTF8.GetString(recovered));
    }

    [TestMethod]
    public void AC1_blob_carries_the_standard_dpapi_version_header()
    {
        // DPAPI blob 头 4 字节是 DWORD 版本号 = 1（小端 01 00 00 00）。
        // 这条是"真的是 DPAPI 产出的"的结构性证据，而不仅是"我们自己加密了一下"。
        var blob = Protector.Protect(Encoding.UTF8.GetBytes(SampleToken));

        Assert.IsTrue(blob.Length >= 4);
        Assert.AreEqual(0x01, blob[0]);
        Assert.AreEqual(0x00, blob[1]);
        Assert.AreEqual(0x00, blob[2]);
        Assert.AreEqual(0x00, blob[3]);
    }

    [TestMethod]
    public void AC1_unprotect_rejects_tampered_garbage_and_does_not_fabricate_plaintext()
    {
        // 换机/被篡改的 blob 必须抛错，而不是返回一堆看似正常的字节
        var garbage = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        Assert.ThrowsException<System.ComponentModel.Win32Exception>(() => Protector.Unprotect(garbage));
    }

    [TestMethod]
    public void Protect_rejects_empty_input()
    {
        Assert.ThrowsException<ArgumentException>(() => Protector.Protect(Array.Empty<byte>()));
    }

    [TestMethod]
    public void AC1_interface_is_the_seam_the_store_uses()
    {
        // Store 只依赖接口，测试与生产共用同一实现（无 fake DPAPI）
        ITokenProtector protector = new DpapiTokenProtector();

        var blob = protector.Protect(Encoding.UTF8.GetBytes(SampleToken));

        Assert.AreEqual(SampleToken, Encoding.UTF8.GetString(protector.Unprotect(blob)));
    }

    private static bool ContainsSubsequence(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return false;
        }

        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }
}
