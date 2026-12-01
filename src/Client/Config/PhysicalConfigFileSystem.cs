using System.Text;
using ClubN1MM.Client.Storage;

namespace ClubN1MM.Client.Config;

/// <summary>
/// <see cref="IConfigFileSystem"/> 的真实现 —— **唯一碰磁盘的地方**（集中审计）。
///
/// <para>编码口径：读写都走 <b>UTF-8 无 BOM</b>；读时 <c>throwOnInvalidBytes</c> 打开，
/// 非法字节抛 <see cref="System.Text.DecoderFallbackException"/>，由编排层转成"拒绝合成"。</para>
/// </summary>
public sealed class PhysicalConfigFileSystem : IConfigFileSystem
{
    private static readonly UTF8Encoding StrictUtf8 =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>无状态，给一个共享实例即可。</summary>
    public static PhysicalConfigFileSystem Instance { get; } = new();

    public bool FileExists(string path) => File.Exists(path);

    public string ReadAllText(string path) => File.ReadAllText(path, StrictUtf8);

    public void WriteAllText(string path, string contents) => File.WriteAllText(path, contents, StrictUtf8);

    /// <summary>
    /// 备份 + 原子替换。**契约**：目标文件要么是替换前的完整内容，要么是替换后的完整内容，绝不出现半份。
    ///
    /// <para>C20 / D3：机制（备份 → <c>File.Move(overwrite: true)</c> → 失败回滚）已抽到
    /// <see cref="AtomicReplace.ReplaceWithBackup"/>，与 <c>PhysicalDataFileSystem.Replace</c> 共用同一处。
    /// 为什么不是 <c>File.Replace</c>（本机 <c>ReplaceFile</c> 被拒）、以及两步法的原子语义，
    /// 见 <see cref="AtomicReplace"/> 的类注释（唯一出处）。</para>
    ///
    /// <para>重名**策略**不在这里：本实现属配置合成那条线，调用方用
    /// <see cref="AtomicReplace.ResolveBackupPath"/> 显式传 <see cref="BackupCollision.Suffix"/>
    /// （顺延 <c>-2</c>/<c>-3</c>，与数据落地的 <see cref="BackupCollision.Fail"/> 故意不同）。</para>
    /// </summary>
    public void Replace(string sourcePath, string destinationPath, string? backupPath)
        => AtomicReplace.ReplaceWithBackup(sourcePath, destinationPath, backupPath);

    /// <summary>删除；不存在也算成功（清理路径要幂等）。</summary>
    public void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
