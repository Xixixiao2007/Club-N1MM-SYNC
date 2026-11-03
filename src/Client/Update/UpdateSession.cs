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

    /// <param name="install">跑一次安装链（生产传 <c>ProgramInstallService.EnsureRecommendedInstalledAsync</c>）。</param>
    /// <param name="dispose">会话销毁时释放自己持有的资源（生产里是 ApiClient 与下载器）。</param>
    public UpdateSession(
        Func<CancellationToken, Task<ProgramInstallOutcome>> install,
        Action? dispose = null)
    {
        _install = install ?? throw new ArgumentNullException(nameof(install));
        _dispose = dispose;
    }

    /// <summary>跑一次安装链。网络失败按 <see cref="ProgramInstallService"/> 的约定上抛 <see cref="Api.ApiException"/>。</summary>
    public Task<ProgramInstallOutcome> InstallAsync(CancellationToken cancellationToken = default)
        => _install(cancellationToken);

    public void Dispose() => _dispose?.Invoke();
}

/// <summary>
/// 会话工厂：把 <c>(服务器地址, 设备令牌)</c> 变成一套可跑的装配。
/// 这正是 AC2 的可判定点 —— <b>未注册时它一次都不会被调用</b>，所以 <c>ApiClient</c> 根本不会被构造。
/// </summary>
public delegate UpdateSession UpdateSessionFactory(Uri baseAddress, string deviceToken);
