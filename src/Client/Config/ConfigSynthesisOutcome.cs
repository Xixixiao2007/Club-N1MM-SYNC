namespace ClubN1MM.Client.Config;

/// <summary>一次配置合成的结局类别。</summary>
public enum ConfigSynthesisStatus
{
    /// <summary>合成并原子写盘完成（备份已生成）。</summary>
    Succeeded,

    /// <summary>按规则<b>拒绝</b>，磁盘一个字节没动（N1MM 在跑 / ini 缺失 / 白名单未命中 / 共享层不可用…）。</summary>
    Refused,

    /// <summary>已经准备写入，但写/替换失败；<b>原文件未被改动</b>，临时文件已清理。</summary>
    Failed,
}

/// <summary>结局原因（机器可判值；给用户看的措辞走 <see cref="ConfigSynthesisOutcome.Message"/>）。</summary>
public enum ConfigSynthesisReason
{
    /// <summary>成功。</summary>
    Succeeded,

    /// <summary>N1MM 进程在运行（AC4）：拒绝、不写、不强杀。</summary>
    N1mmRunning,

    /// <summary>本机目录里找不到 ini（两种候选名都没有）→ 应提示"N1MM 需先运行一次"。</summary>
    LocalIniMissing,

    /// <summary>本机 ini 读不出来，或<b>不是合法 UTF-8</b>（拒绝，避免把 GBK 文件写成乱码）。</summary>
    LocalIniUnreadable,

    /// <summary>共享层 ini 文件不存在。</summary>
    SharedIniMissing,

    /// <summary>共享层没有可用键值行（含"读不出来"这种客观上空的情况）：拒绝，避免清空本机非白名单键。</summary>
    SharedIniEmpty,

    /// <summary>
    /// 本机 ini 白名单命中数 = 0（版本漂移 / N1MM 尚未配置）：fail-closed 拒绝。
    /// 这是把"静默冲掉个人项"变成"响亮失败"的那道闸。
    /// </summary>
    WhitelistNotMatched,

    /// <summary>写临时文件或替换/备份失败；原文件未变。</summary>
    WriteFailed,
}

/// <summary>
/// 一次配置合成的结论（UI/日志/测试共用同一份证据）。
///
/// <para><b>凭据纪律</b>：<see cref="Message"/> 与 <see cref="Describe"/> 只能出现
/// <b>路径、段名、键名、计数</b>，<b>绝不允许出现任何键值</b> ——
/// 共享层里可能带着比赛上报密码，它连日志都不许进。</para>
/// </summary>
/// <param name="Status">结局类别。</param>
/// <param name="Reason">原因。</param>
/// <param name="Message">可读说明（不含键值）。</param>
/// <param name="UserDirectory">本次定位到的本机目录。</param>
/// <param name="UserDirectoryFromRegistry">目录是否来自注册表（false = 回退）。</param>
/// <param name="IniPath">实际命中的本机 ini 路径（拒绝得早时可能为 null）。</param>
/// <param name="BackupPath">成功时的备份路径（失败/拒绝为 null）。</param>
/// <param name="PersonalKeyMatches">本机 ini 中被白名单命中的<b>键值行条数</b>（版本漂移的可观测证据）。</param>
/// <param name="AddedSections">从共享层追加的新段名（仅段名）。</param>
/// <param name="KeysFromLocal">白名单取本机值的条数。</param>
/// <param name="KeysFromShared">非白名单被共享层覆盖的条数。</param>
/// <param name="KeysAdded">共享层补齐的条数。</param>
/// <param name="KeysDropped">本机独有的非白名单键被丢弃的条数。</param>
/// <param name="Elapsed">耗时。</param>
public sealed record ConfigSynthesisOutcome(
    ConfigSynthesisStatus Status,
    ConfigSynthesisReason Reason,
    string Message,
    string? UserDirectory,
    bool UserDirectoryFromRegistry,
    string? IniPath,
    string? BackupPath,
    int PersonalKeyMatches,
    IReadOnlyList<string> AddedSections,
    int KeysFromLocal,
    int KeysFromShared,
    int KeysAdded,
    int KeysDropped,
    TimeSpan Elapsed)
{
    /// <summary>是否成功（只有成功才动过磁盘且动对了）。</summary>
    public bool IsSuccess => Status == ConfigSynthesisStatus.Succeeded;

    /// <summary>一行诊断（日志/UI 都能用；同样不含键值）。</summary>
    public string Describe() => $"[{Status}/{Reason}] {Message}";
}
