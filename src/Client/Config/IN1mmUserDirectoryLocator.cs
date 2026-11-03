namespace ClubN1MM.Client.Config;

/// <summary>
/// N1MM 用户数据目录的定位结果。
/// </summary>
/// <param name="DirectoryPath">目录绝对路径。</param>
/// <param name="FromRegistry">是否来自注册表 <c>HKCU\Software\N1MM Logger+\UserDir</c>；<c>false</c> = 回退目录。</param>
/// <param name="Detail">可读说明（**只含路径与提示，不含任何键值**）。</param>
public sealed record N1mmUserDirectory(string DirectoryPath, bool FromRegistry, string Detail);

/// <summary>
/// 定位 N1MM 用户数据目录（SPEC §5.6 步骤 1 / AC6）。
///
/// <para>做成接口是为了让测试<b>绝不读真注册表</b>：合成测试只关心"注册表有值 / 没值"两种世界，
/// 真注册表是这台机器的偶然事实，不是契约。</para>
/// </summary>
public interface IN1mmUserDirectoryLocator
{
    /// <summary>解析目录；注册表缺失时回退并标明 <see cref="N1mmUserDirectory.FromRegistry"/> = false。</summary>
    N1mmUserDirectory Resolve();
}
