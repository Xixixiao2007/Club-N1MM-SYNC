using System.Globalization;

namespace ClubN1MM.Client.Storage;

/// <summary>
/// 备份名重名时怎么办。**差异是故意的**，不是可以随手抹平的重复：
/// <list type="bullet">
///   <item><see cref="Fail"/> —— 数据落地（C12 AC5）：同一秒已有备份占着名字就**响亮失败**，
///         绝不覆盖、也绝不删掉既有备份（它可能是并发落地或别的调用方建的）。</item>
///   <item><see cref="Suffix"/> —— 配置合成（T5）：顺延 <c>-2</c>、<c>-3</c>…，因为配置合成本来就
///         允许同一秒里连做几次（每次都要留一份"合成前"的安全网）。</item>
/// </list>
/// </summary>
internal enum BackupCollision
{
    /// <summary>重名即失败（数据落地）。</summary>
    Fail,

    /// <summary>重名顺延 <c>-2</c>/<c>-3</c>…（配置合成）。</summary>
    Suffix,
}

/// <summary>
/// "备份 + 原子替换"的**唯一**实现，以及备份名的**唯一**命名处（C20 / D3）。
///
/// <para><b>为什么抽出来</b>：这段逻辑原先在 <c>PhysicalDataFileSystem.Replace</c> 与
/// <c>PhysicalConfigFileSystem.Replace</c> 里逐字同源，命名格式又在 <c>DataPackageApplyService</c> 与
/// <c>ConfigSynthesisService</c> 各写一份 —— 任何未来的修补（只读属性 / 时间戳 / 长路径 /
/// "不能删别人的备份"）都得两地各改一次，漏一处就是"C11 修好了、C12 还带着"。</para>
///
/// <para><b>为什么不是 <c>File.Replace</c></b>：本机 Win32 <c>ReplaceFile</c> 被拒
/// （<c>System.UnauthorizedAccessException: Access to the path is denied</c>，工作区与 <c>%TEMP%</c> 都一样，
/// 见 AGENTS.md 硬事实 6）；而同卷的 <c>MoveFileEx(MOVEFILE_REPLACE_EXISTING)</c>
/// （<c>File.Move(overwrite: true)</c>）正常。所以拆成"先完整备份、再原子改名"两步，
/// 语义不变：目标要么是替换前的完整内容，要么是替换后的完整内容，绝不出现半份。</para>
/// </summary>
internal static class AtomicReplace
{
    /// <summary>备份名中缀：<c>&lt;文件名&gt;.bak-&lt;yyyyMMddHHmmss&gt;</c>。</summary>
    public const string BackupInfix = ".bak-";

    /// <summary>重名顺延的尝试上限（沿用 T5 既有值，本票不重新拍）。</summary>
    private const int MaxBackupAttempts = 1000;

    /// <summary>
    /// 备份名的**唯一**出处：<c>&lt;实际命中的文件名&gt;.bak-&lt;yyyyMMddHHmmss&gt;</c>。
    ///
    /// <para>票面把第二个参数写作 <c>utcNow</c>；这里叫 <c>timestamp</c>，因为注入的时钟给的是**本机墙钟**
    /// （<c>Func&lt;DateTime&gt;</c> 不承诺 UTC），名字写 <c>utcNow</c> 会误导调用方以为格式里含时区 ——
    /// 而 <c>yyyyMMddHHmmss</c> 只是一个不带时区的本地墙钟快照。行为与票面一致。</para>
    /// </summary>
    /// <param name="targetPath">被替换的目标文件路径（备份名以它为准，<b>不是</b>暂存位路径）。</param>
    /// <param name="timestamp">命名用的时间戳（来自注入的时钟）。</param>
    public static string BackupName(string targetPath, DateTime timestamp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        return string.Concat(
            targetPath,
            BackupInfix,
            timestamp.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 解析最终备份路径，重名策略在这里**显式传入**（本票要抽的是助手与命名格式，不是策略）。
    /// </summary>
    /// <param name="targetPath">被替换的目标文件路径。</param>
    /// <param name="timestamp">命名用的时间戳（来自注入的时钟）。</param>
    /// <param name="onCollision">重名策略：数据落地 <see cref="BackupCollision.Fail"/>、配置合成 <see cref="BackupCollision.Suffix"/>。</param>
    /// <param name="fileExists">存在性判定（注入，便于用假文件系统测策略本身）。</param>
    /// <exception cref="IOException">策略为 <see cref="BackupCollision.Fail"/> 且名字已被占；或顺延次数耗尽。</exception>
    public static string ResolveBackupPath(
        string targetPath,
        DateTime timestamp,
        BackupCollision onCollision,
        Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(fileExists);

        var basePath = BackupName(targetPath, timestamp);
        if (!fileExists(basePath))
        {
            return basePath;
        }

        switch (onCollision)
        {
            case BackupCollision.Fail:
                // 数据落地（C12 AC5）：响亮失败。调用方据此报 FailedWrite，落点文件一字不动。
                throw new IOException($"备份路径已存在，拒绝覆盖：{basePath}");

            case BackupCollision.Suffix:
                for (var attempt = 2; attempt <= MaxBackupAttempts; attempt++)
                {
                    var candidate = string.Concat(basePath, "-", attempt.ToString(CultureInfo.InvariantCulture));
                    if (!fileExists(candidate))
                    {
                        return candidate;
                    }
                }

                throw new IOException("备份文件重名过多，已放弃写入");

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(onCollision), onCollision, "未知的重名策略（Fail / Suffix）");
        }
    }

    /// <summary>
    /// 备份 + 原子替换。**备份路径必须不存在**：调用方用 <see cref="ResolveBackupPath"/> 定策略，
    /// 这里的预检是最后一道安全网（并发下有人抢建了同名备份时也一样拒绝）。
    /// </summary>
    /// <param name="sourcePath">新内容所在的暂存位。</param>
    /// <param name="destinationPath">被替换的目标文件。</param>
    /// <param name="backupPath">备份路径；<c>null</c> = 没有旧内容可备（首次落地）。</param>
    /// <exception cref="IOException">备份名已被占用、备份/替换失败（失败时已回滚本次备份）。</exception>
    public static void ReplaceWithBackup(string sourcePath, string destinationPath, string? backupPath)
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
                // **这一份不是我们建的**：预检之后、复制之前，另一个调用方（同秒的并发落地）把它建好了。
                // "绝不覆盖**也绝不删除**既有备份" —— 清掉它就是删别人的文件。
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
            // 本机可用的同卷原子替换：MoveFileEx(MOVEFILE_REPLACE_EXISTING)。
            // **不要**换成 File.Replace（ReplaceFile）—— 本机被拒，见类注释。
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
    public static void TryDeleteFile(string path)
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

    /// <summary>
    /// 这个 <see cref="IOException"/> 是不是"目标已存在"（预检之后被别人抢建）。
    /// 80 = ERROR_FILE_EXISTS、183 = ERROR_ALREADY_EXISTS；<c>HResult</c> 是它们加 <c>0x80070000</c>。
    /// </summary>
    private static bool IsAlreadyExists(IOException ex)
        => ex.HResult is unchecked((int)0x80070050) or unchecked((int)0x800700B7);
}
