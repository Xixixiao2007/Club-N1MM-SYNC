using ClubN1MM.Client.Installer;

namespace ClubN1MM.Client.Update;

/// <summary>
/// 一次"已注册"周期所需要的整套装配：带令牌的 HTTP 客户端 + 调既有安装编排的委托。
///
/// 做成对象（而不是让 <see cref="UpdateCycle"/> 自己 new 一堆东西）的理由很硬：
/// 测试要能把"安装动作"换成一个返回固定结局的委托 —— 否则每条用例都得真下载、真起安装器。
/// 生产装配见 <see cref="UpdateCycle.CreateProductionSession"/>。
/// </summary>
public sealed class UpdateSession : IDisposable
{
    private readonly Func<CancellationToken, Task<ProgramInstallOutcome>> _install;
    private readonly Action? _dispose;
    private readonly ConfigStepRunner? _applyConfig;
    private readonly DataStepRunner? _applyData;

    /// <param name="install">跑一次安装链（生产传 <c>ProgramInstallService.EnsureRecommendedInstalledAsync</c>）。</param>
    /// <param name="dispose">会话销毁时释放自己持有的资源（生产里是 ApiClient 与下载器）。</param>
    /// <param name="applyConfig">
    /// C14：让选中的配置包生效（生产传 <see cref="ConfigDataSteps.ApplyConfigAsync"/>）。
    /// 省略 = 本会话不提供配置落地这一步 —— 手工装配的测试替身可以不给，生产装配永远给。
    /// </param>
    /// <param name="applyData">C14：让服务器当前的数据包生效（生产传 <see cref="ConfigDataSteps.ApplyDataAsync"/>）。</param>
    public UpdateSession(
        Func<CancellationToken, Task<ProgramInstallOutcome>> install,
        Action? dispose = null,
        ConfigStepRunner? applyConfig = null,
        DataStepRunner? applyData = null)
    {
        _install = install ?? throw new ArgumentNullException(nameof(install));
        _dispose = dispose;
        _applyConfig = applyConfig;
        _applyData = applyData;
    }

    /// <summary>跑一次安装链。网络失败按 <see cref="ProgramInstallService"/> 的约定上抛 <see cref="Api.ApiException"/>。</summary>
    public Task<ProgramInstallOutcome> InstallAsync(CancellationToken cancellationToken = default)
        => _install(cancellationToken);

    /// <summary>本会话是否装配了「配置落地」这一步（生产装配恒为 true）。</summary>
    public bool HasConfigStep => _applyConfig is not null;

    /// <summary>本会话是否装配了「数据落地」这一步（生产装配恒为 true）。</summary>
    public bool HasDataStep => _applyData is not null;

    /// <summary>让选中的配置包生效。调用方必须先看 <see cref="HasConfigStep"/>。</summary>
    public Task<ConfigStepOutcome> ApplyConfigAsync(Guid selectedPackageId, CancellationToken cancellationToken = default)
        => (_applyConfig ?? throw new InvalidOperationException(
            "本会话没有装配「配置落地」这一步（HasConfigStep 为 false）"))(selectedPackageId, cancellationToken);

    /// <summary>让服务器当前的数据包生效。调用方必须先看 <see cref="HasDataStep"/>。</summary>
    public Task<DataStepOutcome> ApplyDataAsync(CancellationToken cancellationToken = default)
        => (_applyData ?? throw new InvalidOperationException(
            "本会话没有装配「数据落地」这一步（HasDataStep 为 false）"))(cancellationToken);

    public void Dispose() => _dispose?.Invoke();
}

/// <summary>
/// 一步"让选中的配置包生效"（C14）。参数是<b>设置里选中的包 id</b>；"选中的包是否还在
/// <c>/api/state</c> 的 <c>configs[]</c> 里"由实现方判定（AC3：不在 → 已下架，绝不改选别的）。
/// </summary>
public delegate Task<ConfigStepOutcome> ConfigStepRunner(Guid selectedPackageId, CancellationToken cancellationToken);

/// <summary>一步"让服务器当前的数据包生效"（C14）。</summary>
public delegate Task<DataStepOutcome> DataStepRunner(CancellationToken cancellationToken);

/// <summary>
/// 会话工厂：把 <c>(服务器地址, 设备令牌)</c> 变成一套可跑的装配。
/// 这正是 AC2 的可判定点 —— <b>未注册时它一次都不会被调用</b>，所以 <c>ApiClient</c> 根本不会被构造。
/// </summary>
public delegate UpdateSession UpdateSessionFactory(Uri baseAddress, string deviceToken);
