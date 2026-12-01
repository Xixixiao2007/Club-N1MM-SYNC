using ClubN1MM.Client.Storage;

namespace ClubN1MM.Client.Data;

/// <summary>
/// <see cref="IDataFileSystem"/> 的真实现 —— 数据包这条线上**唯一碰磁盘的地方**（集中审计）。
///
/// <para>与 T5 的 <c>PhysicalConfigFileSystem</c> 共用同一个助手
/// <see cref="AtomicReplace.ReplaceWithBackup"/>（C20 / D3：原先两处逐字同源，改一处漏一处）。
/// 两码事在这里分工：<b>机制</b>（备份 → 原子改名）在助手，<b>策略</b>（重名响亮失败）在调用方
/// —— 本实现属数据落地那条线，策略是 <see cref="BackupCollision.Fail"/>。</para>
/// </summary>
public sealed class PhysicalDataFileSystem : IDataFileSystem
{
    /// <summary>无状态，给一个共享实例即可。</summary>
    public static PhysicalDataFileSystem Instance { get; } = new();

    public bool FileExists(string path) => File.Exists(path);

    public void EnsureDirectory(string path) => Directory.CreateDirectory(path);

    /// <summary>
    /// 大小写不敏感地找既有文件名，返回**确切路径**。
    /// 目录不存在时返回 null（不是错误：由调用方决定要不要建）。
    /// </summary>
    public string? ResolveExistingPath(string directory, string fileName)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName) || !Directory.Exists(directory))
        {
            return null;
        }

        foreach (var candidate in Directory.EnumerateFiles(directory))
        {
            if (string.Equals(Path.GetFileName(candidate), fileName, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 备份 + 原子替换。**备份名必须不存在**：重名要响亮失败，绝不覆盖、也绝不删掉既有备份
    /// （AC5；差异见票内「实施口径」—— T5 是重名顺延，本票要求响亮失败）。
    ///
    /// <para>C20 / D3：实现已抽到 <see cref="AtomicReplace.ReplaceWithBackup"/> —— 与
    /// <c>PhysicalConfigFileSystem.Replace</c> 共用同一处，这里只做转发。重名**策略**不在这里：
    /// 调用方用 <see cref="AtomicReplace.ResolveBackupPath"/> 显式传 <see cref="BackupCollision.Fail"/>。</para>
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
