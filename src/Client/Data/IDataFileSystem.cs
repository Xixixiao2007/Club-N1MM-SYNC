namespace ClubN1MM.Client.Data;

/// <summary>
/// 数据包落地用到的<b>文件系统边界</b>（C12 AC6 的失败注入点）。
///
/// <para>单独抽出来的唯一理由与 T5 的 <c>IConfigFileSystem</c> 相同：要在"备份"与"替换"两步分别注入失败，
/// 并断言落点文件完好、暂存文件被清理。不抽这一层，"不留半个文件"就只是读代码读出来的结论。</para>
///
/// <para><b>为什么不复用 <see cref="ClubN1MM.Client.Config.IConfigFileSystem"/></b>：那是文本接口
/// （<c>ReadAllText</c>/<c>WriteAllText</c>），数据文件是字节；且给它加一个 <c>EnsureDirectory</c>
/// 会波及它的 3 个实现与 T5 的 28 条用例。这里 4 个方法、2 个实现，影响面更小。</para>
/// </summary>
public interface IDataFileSystem
{
    /// <summary>文件是否存在。</summary>
    bool FileExists(string path);

    /// <summary>目录不存在就建（<c>SupportFiles</c> 在 N1MM 首运行时本来就会被建，这里只是补齐）。</summary>
    void EnsureDirectory(string path);

    /// <summary>
    /// 在 <paramref name="directory"/> 里按<b>大小写不敏感</b>找名为 <paramref name="fileName"/> 的既有文件，
    /// 返回它的<b>确切路径</b>（保留磁盘上的原始拼写）；没有就返回 null。
    ///
    /// <para>为什么需要它：仅大小写不同的替换（<c>MoveFileEx(REPLACE_EXISTING)</c>）会成功，
    /// 但会把目录项**改名成目标拼写**（本机探针实测，见 `.scratch/evidence/C12-landing-probe.log`）。
    /// 照服务端拼写（`MASTER.SCP`）写盘就会悄悄改掉用户目录里 `master.scp` 的名字。
    /// 先拿到既有拼写、再用它去替换，才叫"不改用户文件的名字"。</para>
    /// </summary>
    string? ResolveExistingPath(string directory, string fileName);

    /// <summary>
    /// 备份 + 用 <paramref name="sourcePath"/> 原子替换 <paramref name="destinationPath"/>：
    /// 先把目的地当前内容完整备份到 <paramref name="backupPath"/>（必须不存在，重名**响亮失败**），
    /// 再同卷原子改名。契约：目的地要么是替换前的完整内容，要么是替换后的完整内容，绝不出现半份。
    /// </summary>
    void Replace(string sourcePath, string destinationPath, string? backupPath);

    /// <summary>删除文件；文件不存在也算成功（清理路径要幂等）。</summary>
    void Delete(string path);
}
