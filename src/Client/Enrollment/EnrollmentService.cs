using ClubN1MM.Client.Api;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Update;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Enrollment;

/// <summary>
/// SPEC §5.2 首次运行的三步编排：
/// ① 服务器地址 + 邀请码 → <c>POST /api/enroll</c> → 令牌 DPAPI 加密存本地；
/// ② 检测本机 N1MM 版本；未安装则提示"先装一次官方版"（**不**静默安装）；
/// ③ 记录 <c>%LOCALAPPDATA%\ClubN1MM\settings.json</c>。
///
/// 顺序上先换令牌再探测版本：探测纯本机、不会失败到需要回滚，
/// 而 enroll 失败时磁盘上必须什么都没留下（AC1 的可判定点之一）。
///
/// <para><b>T15 AC1/AC2</b>：<see cref="EnrollAsync"/> 在设置落盘**之后**自动注册驱动
/// <c>--check</c> 的计划任务（复用 T13 的 <see cref="ScheduledTaskRegistrar"/>，不新写一套）。
/// 注册失败不得让 enroll 失败（用户的头等目标是加入俱乐部），但必须可见：
/// 结论进 <see cref="EnrollmentOutcome.TaskRegistration"/> + 进 <see cref="IUpdateCheckLog"/>。
/// 两个依赖都是**可选参数、默认 null**（null = 不注册），所以既有构造点一字不改，
/// 生产装配只由 <see cref="CreateDefault"/> 负责。</para>
/// </summary>
public sealed class EnrollmentService
{
    /// <summary>
    /// T15：enroll 路径上的注册超时。**刻意比 CLI 短**（CLI 仍是 T13 的 60 秒）。
    ///
    /// 理由：<see cref="EnrollAsync"/> 是首次运行窗体 <c>await</c> 的那一行；若 Task Scheduler 服务卡住，
    /// 用户会看到一个 60 秒无响应的窗体，才被告知"注册失败但加入成功"——这比失败本身更伤体验。
    /// <c>schtasks /create</c> 正常是亚秒级，15 秒已极宽裕。**不改**
    /// <see cref="ScheduledTaskRegistrar.CreateDefault"/> 的默认值：`--register-task` 的行为必须不变（AC5）。
    /// </summary>
    public static readonly TimeSpan EnrollRegistrationTimeout = TimeSpan.FromSeconds(15);

    private readonly ClientSettingsStore _store;
    private readonly InstalledVersionProbe _probe;
    private readonly Func<string> _machineName;
    private readonly Func<Uri, ApiClient> _apiClientFactory;
    private readonly ScheduledTaskRegistrar? _taskRegistrar;
    private readonly ScheduledTaskDefinition? _taskDefinition;
    private readonly IUpdateCheckLog? _log;

    /// <param name="store">设置与令牌的出处。</param>
    /// <param name="probe">本机版本探测器。</param>
    /// <param name="machineName">机器名来源（测试注入固定值）。</param>
    /// <param name="apiClientFactory">ApiClient 工厂（测试注入替身）。</param>
    /// <param name="taskRegistrar">计划任务注册器（T15；null = 不注册）。与 <paramref name="taskDefinition"/> 成对出现。</param>
    /// <param name="taskDefinition">任务定义（T15；null = 不注册）。</param>
    /// <param name="log">结局日志（T15；null = 不写日志）。</param>
    public EnrollmentService(
        ClientSettingsStore store,
        InstalledVersionProbe probe,
        Func<string>? machineName = null,
        Func<Uri, ApiClient>? apiClientFactory = null,
        ScheduledTaskRegistrar? taskRegistrar = null,
        ScheduledTaskDefinition? taskDefinition = null,
        IUpdateCheckLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(probe);

        // 半接线是装配 bug：宁可构造期就炸，也不许静默退化成"不注册"（那会让自动更新悄悄失效）。
        if ((taskRegistrar is null) != (taskDefinition is null))
        {
            throw new ArgumentException(
                "taskRegistrar 与 taskDefinition 必须同时提供或同时为 null（半套注册配置是装配 bug）",
                taskRegistrar is null ? nameof(taskDefinition) : nameof(taskRegistrar));
        }

        _store = store;
        _probe = probe;
        _machineName = machineName ?? (static () => Environment.MachineName);
        _apiClientFactory = apiClientFactory ?? (static uri => new ApiClient(uri));
        _taskRegistrar = taskRegistrar;
        _taskDefinition = taskDefinition;
        _log = log;
    }

    /// <summary>
    /// 生产装配：临时/默认目录 + DPAPI + SPEC §5.3 的两条版本路径
    /// + T15 的真注册器/真定义/真日志。
    /// </summary>
    public static EnrollmentService CreateDefault(ClientSettingsStore? store = null)
        => new(
            store ?? new ClientSettingsStore(new DpapiTokenProtector()),
            InstalledVersionProbe.CreateDefault(),
            taskRegistrar: new ScheduledTaskRegistrar(new SchTasksProcessRunner(EnrollRegistrationTimeout)),
            taskDefinition: ScheduledTaskDefinition.CreateDefault(),
            log: UpdateCheckLog.CreateDefault());

    /// <summary>本机是否已完成过首次运行（决定是否还要弹首次运行 UI）。</summary>
    public bool IsEnrolled() => _store.Exists;

    /// <summary>
    /// 完成 enroll 并落地身份。失败（地址非法 / 邀请码被拒 / 网络不可达）时**不写任何本地文件**，
    /// 异常原样上抛（<see cref="ApiException"/> / <see cref="ArgumentException"/>）。
    ///
    /// <para>enroll 成功后自动注册计划任务：注册失败**不改变**本方法的成败（AC2），
    /// 结论见 <see cref="EnrollmentOutcome.TaskRegistration"/> 与日志。</para>
    /// </summary>
    public async Task<EnrollmentOutcome> EnrollAsync(
        string serverUrl,
        string inviteCode,
        CancellationToken cancellationToken = default)
    {
        // 先把明显的输入错误在本地判掉：不发无意义的请求，也不留半份配置
        var baseAddress = ApiClient.ParseBaseAddress(serverUrl);
        if (string.IsNullOrWhiteSpace(inviteCode))
        {
            throw new ArgumentException("邀请码不能为空", nameof(inviteCode));
        }

        var machineName = _machineName();
        EnrollResponse response;

        using (var api = _apiClientFactory(baseAddress))
        {
            response = await api.EnrollAsync(inviteCode.Trim(), machineName, cancellationToken);
        }

        var settings = new ClientSettings
        {
            ServerUrl = baseAddress.ToString().TrimEnd('/'),
            DeviceId = response.DeviceId,
            Role = response.Role,
            CanUpload = response.CanUpload,
        };

        _store.Save(settings, response.Token);

        // T15 的接缝：Save 之后才谈"把自动更新真的打开"。Save 是"enroll 成功"的判定点，
        // 注册失败不回滚它（AC2：用户的头等目标是加入俱乐部）。
        var registration = await TryRegisterScheduledTaskAsync(cancellationToken).ConfigureAwait(false);

        return new EnrollmentOutcome(settings, _probe.Probe(), registration);
    }

    /// <summary>
    /// 注册那条驱动 <c>--check</c> 的计划任务。
    ///
    /// 整段 try/catch（AC2）：任何异常（含 <c>schtasks</c> 非零、找不到 exe、注册器内部 bug、取消）
    /// 都**不得**让 enroll 抛或失败；异常类型名写进 message（R2），否则运维会把"取消/bug"
    /// 误当成"schtasks 拒绝"往错方向查。
    /// </summary>
    private async Task<ScheduledTaskResult?> TryRegisterScheduledTaskAsync(CancellationToken cancellationToken)
    {
        if (_taskRegistrar is null || _taskDefinition is null)
        {
            // 未接线（命令行/测试）→ 一次都不调，也不写日志（没发生的事不记账）。
            return null;
        }

        ScheduledTaskResult result;

        try
        {
            result = await _taskRegistrar
                .RegisterAsync(_taskDefinition, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = new ScheduledTaskResult(
                ScheduledTaskOutcome.RegisterFailed,
                $"registration threw {ex.GetType().Name}: {ex.Message}");
        }

        // 注册结局写进同一份有界日志（票尾第 3 条"把同一结论写进日志"）。
        // 外层再包一次 try/catch：AC2 的"不许拖累 enroll"是结构性的，不依赖某个日志实现自觉。
        if (_log is not null)
        {
            try
            {
                _log.TryAppend(result);
            }
            catch (Exception)
            {
                // 日志是观测，不是功能
            }
        }

        return result;
    }
}
