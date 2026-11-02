namespace ClubN1MM.Client.Security;

/// <summary>
/// 令牌加密的保护器（AC1）。做成接口是为了让存储层只依赖"能加密的东西"，
/// 而测试与生产共用同一个 DPAPI 实现（**不**为测试伪造加密）。
/// </summary>
public interface ITokenProtector
{
    byte[] Protect(byte[] plaintext);

    byte[] Unprotect(byte[] protectedBlob);
}
