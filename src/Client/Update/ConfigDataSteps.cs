using ClubN1MM.Client.Api;
using ClubN1MM.Client.Config;
using ClubN1MM.Client.Data;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Update;

/// <summary>
/// 把「配置落地」与「数据落地」两步接成 <see cref="UpdateSession"/> 能用的委托（C14 AC1–AC3）。
///
/// <para><b>为什么它不躲在 <see cref="UpdateCycle.CreateProductionSession"/> 的闭包里</b>：
/// 闭包里的逻辑测不到，测试就只能测"测试自己复制的一份接线"。本类是普通可构造对象，
/// 用真 <see cref="ApiClient"/> + 真 <see cref="ConfigApplyService"/> / <see cref="DataPackageApplyService"/>
/// 配假定位器就能整条跑通（见 <c>UpdateCycleWiringTests</c>）。</para>
///
/// <para><b><c>/api/state</c> 一个周期只读一次</b>：配置步要 <c>configs[]</c>、数据步要 <c>data</c>，
/// 同一份状态没有必要拉两遍。懒取 + 失败缓存 —— 读失败时第二步不再重复打网络
/// （既省一次注定失败的往返，也让"--check 在网络不可用时别打三次"这件事是结构性的）。</para>
///
/// <para><b>不重复服务内部的任何判定</b>：白名单、fail-closed、备份、原子替换、文件名白名单
/// 全在 C11/C12 里（AC7）。本类只做三件"周期"才有的事：读状态、按选择挑包、把结局包一层。</para>
/// </summary>
public sealed class ConfigDataSteps
{
    private readonly ApiClient _api;
    private readonly ConfigApplyService _config;
    private readonly DataPackageApplyService _data;
    private readonly Action<string>? _log;

    /// <summary>本周期读到的状态（懒取一次）。</summary>
    private CompositionState? _state;

    /// <summary>读状态失败的原因（非 null = 本周期不再重试，第二步直接复用这个结论）。</summary>
    private string? _stateFault;

    /// <param name="api">读 <c>/api/state</c> 的通道（与安装链共用同一个，令牌/地址只装配一次）。</param>
    /// <param name="config">C11 的配置应用服务（原样调用，不改语义）。</param>
    /// <param name="data">C12 的数据包应用服务（原样调用，不改语义）。</param>
    /// <param name="log">诊断日志（只写结局名与包标识，不写任何键值）。</param>
    public ConfigDataSteps(
        ApiClient api,
        ConfigApplyService config,
        DataPackageApplyService data,
        Action<string>? log = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _log = log;
    }

    /// <summary>
    /// 让<b>设置里选中的</b>配置包在本机生效（AC3）。
    ///
    /// <para>选中的 id 不在本次 <c>configs[]</c> 里 → <see cref="UpdateStepSkipReason.NotOffered"/>，
    /// <b>不改成任意其它配置</b>：成员机器上"我选的那一份"与"服务器随手给的另一份"是两件事，
    /// 后者可能带着别人的操作员名或比赛号。</para>
    /// </summary>
    public async Task<ConfigStepOutcome> ApplyConfigAsync(Guid selectedPackageId, CancellationToken cancellationToken = default)
    {
        var state = await StateAsync(cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            return ConfigStepOutcome.NotRun(
                UpdateStepSkipReason.CheckFailed,
                $"config: check-failed(读不到 /api/state：{_stateFault})；未下载、未改动任何文件");
        }

        var option = state.Configs.FirstOrDefault(item => item.PackageId == selectedPackageId);
        if (option is null)
        {
            return ConfigStepOutcome.NotRun(
                UpdateStepSkipReason.NotOffered,
                $"config: not-offered({selectedPackageId:D})；设置里选中的配置包不在服务器本次下发的 configs[] 里"
                + "（已下架或已被删除）；不改选其它配置，本机 ini 一字未动");
        }

        var outcome = await _config.ApplyAsync(option, cancellationToken).ConfigureAwait(false);
        Log($"配置步：{outcome.Describe()}");
        return ConfigStepOutcome.FromService(outcome);
    }

    /// <summary>
    /// 让服务器当前的数据包在本机生效。服务器本次没有数据包 → <see cref="UpdateStepSkipReason.Skipped"/>
    /// （无事可做，不算失败）。
    /// </summary>
    public async Task<DataStepOutcome> ApplyDataAsync(CancellationToken cancellationToken = default)
    {
        var state = await StateAsync(cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            return DataStepOutcome.NotRun(
                UpdateStepSkipReason.CheckFailed,
                $"data: check-failed(读不到 /api/state：{_stateFault})；未拉清单、未改动任何文件");
        }

        if (state.Data is not { } data)
        {
            return DataStepOutcome.NotRun(
                UpdateStepSkipReason.Skipped,
                "data: skipped(no-data-package)；服务器本次没有下发数据包，未改动任何文件");
        }

        var outcome = await _data.ApplyAsync(data, cancellationToken).ConfigureAwait(false);
        Log($"数据步：{outcome.Describe()}");
        return DataStepOutcome.FromService(outcome);
    }

    /// <summary>
    /// 本周期唯一的一次 <c>/api/state</c>：成功就缓存，失败就把原因缓存起来（第二步不再打网络）。
    /// 只把 <see cref="ApiException"/>（服务端不可达 / 响应不可解析 / 非 2xx）翻译成"这一步没做成"；
    /// 其它异常是 bug，照既有纪律**炸出来**，不吞成假绿。
    /// </summary>
    private async Task<CompositionState?> StateAsync(CancellationToken cancellationToken)
    {
        if (_state is not null)
        {
            return _state;
        }

        if (_stateFault is not null)
        {
            return null;
        }

        try
        {
            _state = await _api.GetStateAsync(cancellationToken).ConfigureAwait(false);
            return _state;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiException ex)
        {
            _stateFault = ex.Message;
            return null;
        }
    }

    private void Log(string message) => _log?.Invoke(message);
}
