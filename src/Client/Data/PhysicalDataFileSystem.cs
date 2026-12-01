namespace ClubN1MM.Client.Data;

/// <summary>
/// <see cref="IDataFileSystem"/> 的真实现 —— 数据包这条线上**唯一碰磁盘的地方**（集中审计）。
///
/// <para>与 T5 的 <c>PhysicalConfigFileSystem.Replace</c> 同一套两步法，理由也同源：
/// 本机 Win32 <c>ReplaceFile</c>（.NET <c>File.Replace</c>）被拒
/// （<c>UnauthorizedAccessException</c>，见 AGENTS.md 硬事实 6），而同卷的
/// <c>MoveFileEx(MOVEFILE_REPLACE_EXISTING)</c>（<c>File.Move(overwrite: true)</c>）正常。</para>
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
    /// </summary>
    public void Replace(string sourcePath, string destinationPath, string? backupPath)
    {
        if (backupPath is not null)
        {
            if (File.Exists(backupPath))
            {
                throw new IOException($"备份路径已存在，拒绝覆盖：{backupPath}");
            }

            try
            {
                // overwrite:false = CopyFileW(bFailIfExists:TRUE)。探针实测：既有备份会原样保留、
                // 调用以 ERROR_FILE_EXISTS 失败（.scratch/evidence/C12-landing-probe.log §5b）。
                File.Copy(destinationPath, backupPath, overwrite: false);
            }
            catch (IOException ex) when (IsAlreadyExists(ex))
            {
                // **这一份不是我们建的**：预检之后、复制之前，另一个调用方（同秒的并发落地）
                // 把它建好了。AC5 说"绝不覆盖**也绝不删除**既有备份" —— 清掉它就是删别人的文件。
                throw;
            }
            catch
            {
                // 走到这里说明"调用前它不存在"，而这个失败也不是"已存在"，
                // 所以残留只可能是本次 copy 留下的半份 —— 清掉它是安全的。
                TryDeleteFile(backupPath);
                throw;
            }
        }

        try
        {
            File.Move(sourcePath, destinationPath, overwrite: true);
        }
        catch
        {
            // 替换没成功：清掉**本次刚做的**备份，事务回到"什么都没发生"
            if (backupPath is not null)
            {
                TryDeleteFile(backupPath);
            }

            throw;
        }
    }

    /// <summary>删除；不存在也算成功（清理路径要幂等）。</summary>
    public void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// 这个 IOException 是不是"目标已存在"（预检之后被别人抢建）。
    /// 80 = ERROR_FILE_EXISTS、183 = ERROR_ALREADY_EXISTS；<c>HResult</c> 是它们加 <c>0x80070000</c>。
    /// </summary>
    private static bool IsAlreadyExists(IOException ex)
        => ex.HResult is unchecked((int)0x80070050) or unchecked((int)0x800700B7);

    private static void TryDeleteFile(string path)    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            // 备份可能继承目标的只读属性（File.Copy 会带上属性）——先清掉才删得动
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理尽力而为：失败也不能掩盖原始异常
        }
    }
}
