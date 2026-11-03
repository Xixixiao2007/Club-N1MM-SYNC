namespace ClubN1MM.Client.Config;

/// <summary>
/// 配置合成用到的<b>文件读写边界</b>。
///
/// <para>单独抽出来的唯一理由是 AC5：要在"写临时文件"与"替换/备份"两步分别注入失败，
/// 并断言原文件完好、临时文件被清理。测试用这个接口包住真实现，
/// 于是"原子写"是可证的，而不是"读代码觉得它原子"。</para>
/// </summary>
public interface IConfigFileSystem
{
    /// <summary>文件是否存在。</summary>
    bool FileExists(string path);

    /// <summary>
    /// 读全文：<b>UTF-8 无 BOM</b>；遇到非法 UTF-8 字节必须抛 <see cref="System.Text.DecoderFallbackException"/>，
    /// 不许静默替换成 U+FFFD —— 否则会把 GBK 文件"读成"乱码再写回去，等于损坏用户配置。
    /// </summary>
    string ReadAllText(string path);

    /// <summary>写全文：UTF-8 无 BOM，覆盖已有内容。</summary>
    void WriteAllText(string path, string contents);

    /// <summary>
    /// 备份 + 用 <paramref name="sourcePath"/> 原子替换 <paramref name="destinationPath"/>：
    /// 先把替换前的目的地内容**完整**备份到 <paramref name="backupPath"/>，再同卷原子改名换上新的。
    /// 契约：目标文件永远不会出现半份内容；失败时不改变目标、不清掉旧备份以外的任何东西
    /// （具体两步实现的理由见 <see cref="PhysicalConfigFileSystem.Replace"/>）。
    /// </summary>
    void Replace(string sourcePath, string destinationPath, string? backupPath);

    /// <summary>删除文件；文件不存在也算成功。</summary>
    void Delete(string path);
}
