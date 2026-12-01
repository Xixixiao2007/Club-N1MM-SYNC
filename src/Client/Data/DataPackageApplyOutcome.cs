namespace ClubN1MM.Client.Data;

/// <summary>
/// 一次"数据包落地"的结局类别（C12 AC2）。
///
/// <para><b>五个来自票面，两个来自拒绝</b>：AC2 列了 <c>Applied</c> / <c>RefusedNotInstalled</c> /
/// <c>FailedDownload</c> / <c>FailedChecksum</c> / <c>FailedWrite</c>；AC3 又要求"未知文件名必须拒绝并报
/// 「未知数据文件」"，而那五个值里没有一个能承载"名字不合法"（<c>FailedWrite</c> 是写盘失败）
/// → 加 <see cref="RefusedUnknownFile"/>。C17/D23 再要求"清单零成员"单独成形（见
/// <see cref="RefusedEmptyPackage"/>）→ 七个。原有五个一个不少，拒绝各自成形。
/// 理由与偏离记录见 <c>tickets/C12-client-data-package.md</c> 与 <c>tickets/C17-empty-data-manifest.md</c>。</para>
/// </summary>
public enum DataPackageApplyStatus
{
    /// <summary>清单里每个文件都下载成功、校验通过、备份并替换完成。</summary>
    Applied,

    /// <summary>本机没有 N1MM 的 UserDir（没装 / 从没运行过）→ 拒绝，连清单都不拉。</summary>
    RefusedNotInstalled,

    /// <summary>服务端清单里出现了白名单之外的文件名 → 整包拒绝，"未知数据文件"（AC3）。</summary>
    RefusedUnknownFile,

    /// <summary>
    /// 服务端下发了一个数据包，但它的成员清单是<b>零个</b>（C17 / D23）：本机没建目录、没下载成员、没写盘。
    ///
    /// <para><b>为什么不复用 <see cref="Applied"/></b>：<see cref="DataPackageApplyOutcome.IsApplied"/> 的语义是
    /// "本机已与该包一致" —— 空包时磁盘一个字节都没写，按它分支会让 UI / <c>--check</c> 显示"已是最新"，
    /// 与事实不符。</para>
    ///
    /// <para><b>为什么不叫 <see cref="FailedDownload"/></b>：清单拉取与字节下载都没失败，
    /// "失败"的是包里没有成员这件事，用下载失败命名会把排查引向错误的层。</para>
    /// </summary>
    RefusedEmptyPackage,

    /// <summary>拉清单或下载字节失败（HTTP / 网络 / 本地写不进暂存位）。</summary>
    FailedDownload,

    /// <summary>清单里的 sha256 形状非法，或下载到的字节与它不符 → 已丢弃，<b>落点文件一字未动</b>（AC4）。</summary>
    FailedChecksum,

    /// <summary>
    /// 本地写不进去：落点目录建不出来，或备份/替换失败（含"备份名已被占用"）。
    /// 落点文件保持原样，暂存文件已被清理（AC6）。
    /// </summary>
    FailedWrite,
}

/// <summary>单个数据文件的落地结果（一份证据，UI/日志/测试共用）。</summary>
/// <param name="ServerFilename">服务端清单里的名字。</param>
/// <param name="Status">该文件的结局。</param>
/// <param name="Message">可读说明（只含路径与文件名，不含任何配置值）。</param>
/// <param name="LandingPath">落点文件路径（拒绝/未知文件名时可能为 null）。</param>
/// <param name="BackupPath">本次产生的备份路径（没有旧文件或未替换时为 null）。</param>
public sealed record DataFileApplyResult(
    string ServerFilename,
    DataPackageApplyStatus Status,
    string Message,
    string? LandingPath,
    string? BackupPath);

/// <summary>
/// 一次数据包应用的结论（C12 AC2）。
///
/// <para>汇总状态取"最严重的那一个"：任一行不是 <see cref="DataPackageApplyStatus.Applied"/>，
/// 汇总就不是 <c>Applied</c> —— 只报"成功"而不报"哪一个文件失败"等于骗调用方。
/// 逐文件结果在 <see cref="Files"/> 里，调用方据此决定要不要重试。</para>
/// </summary>
/// <param name="Status">汇总结局。</param>
/// <param name="Message">可读说明（只含文件名/路径，不含任何配置值）。</param>
/// <param name="PackageId">本次应用的数据包。</param>
/// <param name="Version">服务器下发的版本标签（只用于消息）。</param>
/// <param name="UserDirectory">定位到的本机 N1MM 目录。</param>
/// <param name="Files">逐文件结果（按清单顺序）。</param>
/// <param name="Elapsed">耗时。</param>
public sealed record DataPackageApplyOutcome(
    DataPackageApplyStatus Status,
    string Message,
    Guid PackageId,
    string? Version,
    string? UserDirectory,
    IReadOnlyList<DataFileApplyResult> Files,
    TimeSpan Elapsed)
{
    /// <summary>
    /// 是否已与服务器下发的数据包一致：每个成员都已生效。
    ///
    /// <para><b>C17 / D23</b>：零成员<b>不算</b>一致 —— 空包落在
    /// <see cref="DataPackageApplyStatus.RefusedEmptyPackage"/>，本属性为 <c>false</c>。
    /// 所以它读作"本次真的让本机与这个包一致了"，而不是"服务器那个包看起来是空的"。</para>
    /// </summary>
    public bool IsApplied => Status == DataPackageApplyStatus.Applied;

    /// <summary>一行诊断（日志/UI 都能用）。</summary>
    public string Describe() => $"[{Status}] {Message}";
}
