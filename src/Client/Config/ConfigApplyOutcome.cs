using ClubN1MM.Shared;

namespace ClubN1MM.Client.Config;

/// <summary>
/// 一次"配置包落地并生效"的结局类别（C11 AC2）。
///
/// <para>七个值逐字对应票面 AC2 的枚举 —— 名字就是契约：<c>ProgramInstallOutcome</c> /
/// <c>UpdateCycleOutcome</c> 同样是"结局枚举而不是抛异常"，好让 <c>--check</c> 与 UI 直接呈现。</para>
/// </summary>
public enum ConfigApplyStatus
{
    /// <summary>下载（或缓存命中）+ 合成 + 原子写盘全部完成。</summary>
    Applied,

    /// <summary>本机没有 N1MM 的 UserDir（没装 / 没运行过）→ 拒绝，连下载都不做。</summary>
    RefusedNotInstalled,

    /// <summary>N1MM 正在运行 → 拒绝；不强杀、不改动任何文件（D7 硬约束）。</summary>
    RefusedN1mmRunning,

    /// <summary>合成器<b>按规则拒绝</b>（白名单未命中 / 本机 ini 缺失 / 共享层不可用…），原因见 <see cref="ConfigApplyOutcome.SynthesisReason"/>。</summary>
    RefusedSynthesis,

    /// <summary>下载这一层失败（HTTP / 网络 / 写不进缓存目录）。</summary>
    FailedDownload,

    /// <summary>下载到的字节与 <c>/api/state</c> 里 <c>configs[].sha256</c> 不符 → 已丢弃，<b>绝不</b>交给合成器（AC3）。</summary>
    FailedChecksum,

    /// <summary>合成已经准备写入，但写/替换失败；原 ini 未变。</summary>
    FailedSynthesis,
}

/// <summary>
/// 一次配置应用的结论（UI / 日志 / 测试共用同一份证据）。
///
/// <para><b>凭据纪律</b>（沿用 T5）：<see cref="Message"/> 与 <see cref="Describe"/> 只允许出现
/// 路径、段名、键名、计数，<b>绝不允许出现任何键值</b> —— 配置包里可能带着比赛上报密码。</para>
/// </summary>
/// <param name="Status">结局类别。</param>
/// <param name="Message">可读说明（不含键值）。</param>
/// <param name="SelectedPackage">本次选中的配置包（服务器下发的引用）。</param>
/// <param name="UserDirectory">定位到的本机 N1MM 目录（未定位时可能为 null）。</param>
/// <param name="SharedIniPath">真正交给合成器的共享层路径（缓存文件或下载落点）。</param>
/// <param name="FromCache">共享层是否来自磁盘缓存（true = 本次没有发下载请求）。</param>
/// <param name="Synthesis">合成器的原始结论（成功/拒绝/失败都在这里，含理由）。</param>
/// <param name="Elapsed">耗时。</param>
public sealed record ConfigApplyOutcome(
    ConfigApplyStatus Status,
    string Message,
    ConfigOption? SelectedPackage,
    string? UserDirectory,
    string? SharedIniPath,
    bool FromCache,
    ConfigSynthesisOutcome? Synthesis,
    TimeSpan Elapsed)
{
    /// <summary>是否真的生效了（只有 <see cref="ConfigApplyStatus.Applied"/> 动过磁盘且动对了）。</summary>
    public bool IsApplied => Status == ConfigApplyStatus.Applied;

    /// <summary>合成器给出的机器可判原因（<see cref="ConfigApplyStatus.RefusedSynthesis"/> 时就是"带原因"的那一项）。</summary>
    public ConfigSynthesisReason? SynthesisReason => Synthesis?.Reason;

    /// <summary>一行诊断（日志/UI 都能用；同样不含键值）。</summary>
    public string Describe() => $"[{Status}] {Message}";
}
