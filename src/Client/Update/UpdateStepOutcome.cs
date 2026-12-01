using ClubN1MM.Client.Config;
using ClubN1MM.Client.Data;

namespace ClubN1MM.Client.Update;

/// <summary>
/// 周期层面才存在的"这一步<b>没有跑</b>"的原因（C14 AC3）。
///
/// <para><b>为什么不把这些值加进 <see cref="ConfigApplyStatus"/> / <see cref="DataPackageApplyStatus"/></b>：
/// 那两个枚举描述的是"服务真的跑了一遍"的结局，而这里描述的是"服务根本没被调用"
/// （没选配置 / 周期未注册 / 读不到 <c>/api/state</c>）。把它们塞进服务枚举会改
/// <c>src/Client/Config/**</c> 与 <c>src/Client/Data/**</c> 的对外词汇 —— C14 AC7 明确不许。
/// 于是分工这样定：<b>服务跑了</b> → 结局名原样借自服务枚举（<see cref="ConfigApplyStatus"/> 的
/// <c>ToString()</c>，不造同义词）；<b>服务没跑</b> → 才用这里的原因。</para>
/// </summary>
public enum UpdateStepSkipReason
{
    /// <summary>
    /// 无事可做：配置步 = 设置里没有选中配置包（AC3 的稳定名就是 <c>Skipped</c>）；
    /// 数据步 = 服务器本次没有下发数据包。
    /// </summary>
    Skipped,

    /// <summary>
    /// 配置步：设置里选中的包<b>不在</b>本次 <c>/api/state</c> 的 <c>configs[]</c> 里（已下架或被删除）。
    /// 结局必须稳定地停在这里 —— <b>绝不改选任何其它配置</b>（AC3）。
    /// </summary>
    NotOffered,

    /// <summary>周期整体早退（未注册 / 配置损坏）：两步都没跑，一个 HTTP 请求都没发。</summary>
    NotEnrolled,

    /// <summary>读 <c>/api/state</c> 失败（服务端不可达 / 响应不可解析）：这一步没法开始。</summary>
    CheckFailed,

    /// <summary>
    /// 本会话没有装配这一步。**只可能出现在测试替身上**：生产装配
    /// （<see cref="UpdateCycle.CreateProductionSession"/>）永远提供两步。
    /// 单列它，是为了"未装配"不被谎报成"没有配置包"。
    /// </summary>
    NotWired,
}

/// <summary>
/// 配置落地这一步在本次周期里的结局（C14 AC2/AC3）。
///
/// <para><see cref="Status"/> 就是 <c>--check</c> 打在 stdout 上的稳定名（AC4）：
/// 服务真跑了 → 与 <see cref="ConfigApplyStatus"/> 逐一对应；没跑 → <see cref="UpdateStepSkipReason"/> 的名字。
/// 两套名字<b>互不重叠</b>（<c>Skipped</c> / <c>NotOffered</c> / … 不在服务枚举里），所以读一个字符串就够了。</para>
/// </summary>
/// <param name="Status">稳定名（机器的判据）。</param>
/// <param name="Message">可读说明（不含键值，沿用 C11 的凭据纪律）。</param>
/// <param name="Apply">服务真跑了才有：<see cref="ConfigApplyOutcome"/> 原样带回，永不重写。</param>
public sealed record ConfigStepOutcome(string Status, string Message, ConfigApplyOutcome? Apply)
{
    /// <summary>是否真的让选中的配置在这台机器上生效了。</summary>
    public bool IsApplied => Apply?.IsApplied ?? false;

    /// <summary>把服务结局原样包一层：状态名取自服务枚举，<b>不重判、不改写文案</b>。</summary>
    public static ConfigStepOutcome FromService(ConfigApplyOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return new ConfigStepOutcome(outcome.Status.ToString(), outcome.Message, outcome);
    }

    /// <summary>服务<b>没有跑</b>：只有原因与一句可读说明。</summary>
    public static ConfigStepOutcome NotRun(UpdateStepSkipReason reason, string message)
        => new(reason.ToString(), message, Apply: null);

    /// <summary>一行诊断（日志/UI 都能用）。</summary>
    public string Describe() => $"[{Status}] {Message}";
}

/// <summary>
/// 数据落地这一步在本次周期里的结局（C14 AC2/AC3）。语义与 <see cref="ConfigStepOutcome"/> 对称。
/// </summary>
/// <param name="Status">稳定名（机器的判据）。</param>
/// <param name="Message">可读说明（只含路径/文件名，不含任何配置值）。</param>
/// <param name="Apply">服务真跑了才有：<see cref="DataPackageApplyOutcome"/> 原样带回。</param>
public sealed record DataStepOutcome(string Status, string Message, DataPackageApplyOutcome? Apply)
{
    /// <summary>
    /// 空数据包的稳定名（C17 AC4 / D23）：小写短横线、无空白，可直接塞进 <c>data=…</c> 那种
    /// <c>key=value</c> 的行里（D24 的行格式要求）。
    /// </summary>
    private const string EmptyPackageStatusName = "refused-empty-package";

    /// <summary>是否真的与服务器下发的数据包一致了（空包不是，见 D23）。</summary>
    public bool IsApplied => Apply?.IsApplied ?? false;

    /// <summary>
    /// 把服务结局原样包一层：状态名取自服务枚举，不重判、不改写文案。
    ///
    /// <para><b>唯一的例外</b>是 <see cref="DataPackageApplyStatus.RefusedEmptyPackage"/>（C17 AC4 / D23）：
    /// 它输出 <see cref="EmptyPackageStatusName"/>。既有六个结局保持枚举名<b>一字不改</b> ——
    /// "词汇表变更一次只改一条，便于回溯"；这条纪律由 <c>UpdateCycleWiringTests</c> 逐值钉住，
    /// 所以这里**不用** <c>switch</c> + <c>default</c> 兜底：兜底会让"将来漏改某个结局"悄悄溜过编译。</para>
    /// </summary>
    public static DataStepOutcome FromService(DataPackageApplyOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return new DataStepOutcome(
            outcome.Status == DataPackageApplyStatus.RefusedEmptyPackage
                ? EmptyPackageStatusName
                : outcome.Status.ToString(),
            outcome.Message,
            outcome);
    }

    /// <summary>服务<b>没有跑</b>：只有原因与一句可读说明。</summary>
    public static DataStepOutcome NotRun(UpdateStepSkipReason reason, string message)
        => new(reason.ToString(), message, Apply: null);

    /// <summary>一行诊断（日志/UI 都能用）。</summary>
    public string Describe() => $"[{Status}] {Message}";
}
