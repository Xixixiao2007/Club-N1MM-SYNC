namespace ClubN1MM.Client.Config;

/// <summary>
/// 一次"共享层导出"的结局类别（C13 AC1）。
///
/// <para>三个值是票面点名的；第四个 <see cref="RefusedOutputExists"/> 是 AC6 逼出来的
/// （票面 AC1 的三值表达不了"输出已存在 → 拒绝"这个结局，套用
/// <see cref="RefusedNotReadable"/> 会让管理员看到的状态行说谎）——
/// 取舍写在 <c>.scratch/plans/C13.md</c> §5 D1 与 <c>.scratch/evidence/C13.md</c>。</para>
/// </summary>
public enum SharedLayerExportStatus
{
    /// <summary>共享层已写出；输出文件是新建的（既有文件不会被覆盖）。</summary>
    Exported,

    /// <summary>本机 ini 读不出来（缺失 / 不是合法 UTF-8 / 打不开）→ 拒绝，一个字节都没写。</summary>
    RefusedNotReadable,

    /// <summary>输出文件已存在 → 拒绝（AC6）：<b>绝不覆盖、绝不删除</b>既有文件。</summary>
    RefusedOutputExists,

    /// <summary>已准备落盘但写/改名失败；输出文件未生成，临时文件已清理。</summary>
    FailedWrite,
}

/// <summary>结局原因（机器可判值；给人看的措辞走 <see cref="SharedLayerExportResult.Message"/>）。</summary>
public enum SharedLayerExportReason
{
    /// <summary>成功。</summary>
    Exported,

    /// <summary>本机 ini 不存在（路径给了，文件没给）。</summary>
    SourceMissing,

    /// <summary>本机 ini 读不出来或不合法 UTF-8（拒绝，避免把 GBK 文件写成乱码）。</summary>
    SourceUnreadable,

    /// <summary>输出路径上已经有文件了（AC6 的响亮拒绝）。</summary>
    OutputAlreadyExists,

    /// <summary>写临时文件或原子改名失败。</summary>
    WriteFailed,
}

/// <summary>
/// 一次共享层导出的结论（CLI / 日志 / 测试共用同一份证据）。
///
/// <para><b>凭据纪律</b>（沿用 T5/C11）：<see cref="Message"/> 与 <see cref="Describe"/>
/// 只允许出现<b>路径、段名、计数</b>，<b>绝不允许出现任何键值</b> ——
/// 本机 ini 里就有比赛上报密码，它连日志都不许进。</para>
/// </summary>
/// <param name="Status">结局类别。</param>
/// <param name="Reason">原因。</param>
/// <param name="Message">可读说明（不含键值）。</param>
/// <param name="SourcePath">读的是哪份本机 ini。</param>
/// <param name="OutputPath">写的是哪份共享层（拒绝得早时也照实带出，便于排查）。</param>
/// <param name="KeptKeys">保留进共享层的键值行条数。</param>
/// <param name="StrippedKeys">因个人层/凭据被剥离的键值行条数。</param>
/// <param name="RemovedSections">因键全被剥离而一并删除的段头名（仅段名）。</param>
/// <param name="Elapsed">耗时。</param>
public sealed record SharedLayerExportResult(
    SharedLayerExportStatus Status,
    SharedLayerExportReason Reason,
    string Message,
    string SourcePath,
    string OutputPath,
    int KeptKeys,
    int StrippedKeys,
    IReadOnlyList<string> RemovedSections,
    TimeSpan Elapsed)
{
    /// <summary>是否真的写出去了（只有它动过磁盘且动对了）。</summary>
    public bool IsExported => Status == SharedLayerExportStatus.Exported;

    /// <summary>一行诊断（日志/CLI 都能用；同样不含键值）。</summary>
    public string Describe() => $"[{Status}/{Reason}] {Message}";
}
