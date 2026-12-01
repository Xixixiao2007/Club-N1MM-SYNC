using ClubN1MM.Client.Installer;

namespace ClubN1MM.Client.Update;

/// <summary>
/// 一次更新周期的结局（T12）。
///
/// 为什么不是直接返回 <see cref="ProgramInstallOutcome"/>：那个类型**没有**"未注册"这一态，
/// 也表达不了"这次检查没做成"。而本票禁止改 <c>Installer/**</c> 的既有枚举，
/// 所以在 <c>Update/</c> 里加一层薄外壳：<see cref="FromInstall"/> 只做状态的一一翻译，
/// 冻结 / 版本比较 / 降级 / 幂等这些**判定一律仍在 <see cref="ProgramInstallService"/> 里**。
/// </summary>
public enum UpdateCycleStatus
{
    /// <summary>本机没配好（无 settings.json / 缺服务器地址 / 缺设备令牌）—— 不是失败，是"要人去注册"。</summary>
    NotEnrolled,

    /// <summary>安装链报告成功（重读版本 == 推荐版）。</summary>
    Succeeded,

    /// <summary>无需动作：已是最新 / 冻结中 / 无推荐版 / 降级需人确认。</summary>
    Skipped,

    /// <summary>已有一次安装在进行（单飞闸门）。</summary>
    Busy,

    /// <summary>安装链报告失败（下载/校验/安装）。</summary>
    Failed,

    /// <summary>这次检查本身没做成（服务端不可达 / 协议不符）。不是安装失败，也别当成"没事"。</summary>
    CheckFailed,
}

/// <param name="Status">周期结局。</param>
/// <param name="Message">给人看的可读原因（安装链的文案原样透传，不在这里重写）。</param>
/// <param name="Install">底层安装链的完整结局；未注册/检查没做成时为 <c>null</c>（不伪造）。</param>
/// <param name="Config">
/// C14：配置落地这一步的结局。三个工厂<b>一律填非 null</b>（AC5）—— 没跑也要留下"为什么没跑"，
/// 否则"配置有没有被尝试过"这件事就只剩猜。
/// </param>
/// <param name="Data">C14：数据落地这一步的结局（同上）。</param>
public sealed record UpdateCycleOutcome(
    UpdateCycleStatus Status,
    string Message,
    ProgramInstallOutcome? Install,
    ConfigStepOutcome? Config = null,
    DataStepOutcome? Data = null)
{
    /// <summary>不需要动作（对计划任务都是"本次不用管"）。<see cref="UpdateCycleStatus.Busy"/> 也算。</summary>
    public bool IsSuccess
        => Status is UpdateCycleStatus.Succeeded or UpdateCycleStatus.Skipped or UpdateCycleStatus.Busy;

    /// <summary>本机没配置（退出码 2 的语义：人去跑首次运行，而不是重试）。</summary>
    public static UpdateCycleOutcome NotEnrolled(string message)
        => new(
            UpdateCycleStatus.NotEnrolled,
            message,
            Install: null,
            Config: ConfigStepOutcome.NotRun(
                UpdateStepSkipReason.NotEnrolled, "config: skipped(not-enrolled)；本次周期没有走到配置落地，未发任何请求"),
            Data: DataStepOutcome.NotRun(
                UpdateStepSkipReason.NotEnrolled, "data: skipped(not-enrolled)；本次周期没有走到数据落地，未发任何请求"));

    /// <summary>这次检查没做成（不伪造安装结局）。</summary>
    public static UpdateCycleOutcome CheckFailed(string message)
        => new(
            UpdateCycleStatus.CheckFailed,
            message,
            Install: null,
            // C14：程序版本检查本身就打不通服务器，两步不再各打一次（理由见 .scratch/evidence/C14.md §取舍 1）
            Config: ConfigStepOutcome.NotRun(
                UpdateStepSkipReason.CheckFailed, "config: skipped(check-failed)；程序版本检查未能连通服务器，本步未执行"),
            Data: DataStepOutcome.NotRun(
                UpdateStepSkipReason.CheckFailed, "data: skipped(check-failed)；程序版本检查未能连通服务器，本步未执行"));

    /// <summary>
    /// 把安装链的结局翻译成周期结局。**只映射状态，不重判**：
    /// 三种 <see cref="ProgramInstallStatus.Skipped"/> 的原因（已是最新/冻结/无推荐版/降级需确认）
    /// 在这里没有任何分支，所以也不可能出现"第二份冻结判定"。
    ///
    /// <para>C14：配置/数据两步的结局<b>原样带上</b>，和安装结局一样不做二次判断 ——
    /// 这就是 D21 的结构性保证：冻结只影响安装那一段，本层没有"冻结时跳过两步"的分支。</para>
    /// </summary>
    public static UpdateCycleOutcome FromInstall(
        ProgramInstallOutcome install,
        ConfigStepOutcome config,
        DataStepOutcome data)
    {
        ArgumentNullException.ThrowIfNull(install);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(data);

        var status = install.Status switch
        {
            ProgramInstallStatus.Succeeded => UpdateCycleStatus.Succeeded,
            ProgramInstallStatus.Skipped => UpdateCycleStatus.Skipped,
            ProgramInstallStatus.Busy => UpdateCycleStatus.Busy,
            ProgramInstallStatus.Failed => UpdateCycleStatus.Failed,
            _ => throw new ArgumentOutOfRangeException(
                nameof(install),
                install.Status,
                "未定义的安装状态：T12 没有给它约定周期结局"),
        };

        return new UpdateCycleOutcome(status, install.Message, install, config, data);
    }

    /// <summary>一行诊断（日志/CLI 都能用）。</summary>
    public string Describe() => $"[{Status}] {Message}";
}
