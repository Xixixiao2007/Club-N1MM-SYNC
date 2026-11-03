using System.Text;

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
    /// <para><b>为什么不是 <c>File.Replace</c>（本机实测事实，证据见 `.scratch/plans/T5.md` §11）</b>：
    /// Win32 <c>ReplaceFile</c> 在本机被拒 —— <c>System.UnauthorizedAccessException: Access to the path is denied</c>，
    /// 工作区与 <c>%TEMP%</c> 都一样；而同一目录的 <c>MoveFileEx(MOVEFILE_REPLACE_EXISTING)</c> 正常。
    /// 所以拆成"先备份、再原子改名两步"，语义不变：</para>
    /// <list type="number">
    ///   <item>把目标**完整复制**成备份（备份失败 → 立刻失败，绝不动目标文件）；</item>
    ///   <item><c>File.Move(temp, target, overwrite: true)</c> —— 即 <c>MoveFileEx(REPLACE_EXISTING)</c>，
    ///         同卷重命名的原子语义；</item>
    ///   <item>替换失败 → 删掉刚做的备份（替换没成功就不留备份垃圾）后原样抛出。</item>
    /// </list>
    /// </summary>
    public void Replace(string sourcePath, string destinationPath, string? backupPath)
    {
        if (backupPath is not null)
        {
            // 重名必须**响亮失败**：备份是"合成前原文件"的唯一副本（AC3 的安全网），
            // 既不许隐式覆盖它，也绝不许把它删掉（并发/别的调用方都可能已经写了一份）。
            if (File.Exists(backupPath))
            {
                throw new IOException($"备份路径已存在，拒绝覆盖：{backupPath}");
            }

            try
            {
                // 备份必须"先完整落盘"；overwrite:false —— 重名顺延由编排层负责
                File.Copy(destinationPath, backupPath, overwrite: false);
            }
            catch
            {
                // 走到这里说明"调用前它不存在"（上面的存在性判定把既有备份挡在外面），
                // 因此这个路径上的残留只可能是本次 copy 留下的半份 —— 清掉它是安全的。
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
            // 替换没成功：清除**本次刚做的**备份，事务回到"什么都没发生"
            if (backupPath is not null)
            {
                TryDeleteFile(backupPath);
            }

            throw;
        }
    }

    private static void TryDeleteFile(string path)
    {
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

    /// <summary>删除；不存在也算成功（清理路径要幂等）。</summary>
    public void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
