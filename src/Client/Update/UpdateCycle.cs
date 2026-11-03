using ClubN1MM.Client.Api;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Versioning;

namespace ClubN1MM.Client.Update;

/// <summary>
/// 「检查并安装推荐版」的<b>一次性</b>编排（T12 AC1）。
///
/// 这个类只做三件事，且顺序不可换：
/// ① 读本机设置；未注册就**原地早退**（AC2：不构造 ApiClient、不发 HTTP）；
/// ② 已注册才经工厂构造一套 <see cref="UpdateSession"/>（带令牌的 ApiClient + 安装编排）；
/// ③ 调既有的 <see cref="ProgramInstallService.EnsureRecommendedInstalledAsync"/>，把结局翻译出来。
///
/// **它不含任何安装判定**：冻结门禁（T6）、"本机已是最新"、D12 不自动降级、并发单飞
/// 全都在 <see cref="ProgramInstallService"/> 里，这里连版本号都不碰。
///
/// 刻意**不做**的事（D8 未决：「常驻托盘 vs 仅计划任务」）：不注册计划任务、不起定时器、
/// 不加托盘、不做开机自启。本类只提供"跑一次"的能力，两种驱动模型都能接。
/// </summary>
public sealed class UpdateCycle
{
    private readonly ClientSettingsStore _store;
    private readonly UpdateSessionFactory _sessionFactory;

    /// <param name="store">本机设置与令牌的出处（生产是 <c>%LOCALAPPDATA%\ClubN1MM</c>）。</param>
    /// <param name="sessionFactory">会话装配工厂；省略即生产装配 <see cref="CreateProductionSession"/>。</param>
    public UpdateCycle(ClientSettingsStore store, UpdateSessionFactory? sessionFactory = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _sessionFactory = sessionFactory ?? CreateProductionSession;
    }

    /// <summary>生产装配：DPAPI 保护器 + SPEC §5.2 的默认目录。</summary>
    public static UpdateCycle CreateDefault(ClientSettingsStore? store = null)
        => new(store ?? new ClientSettingsStore(new DpapiTokenProtector()));

    /// <summary>跑一次完整周期。除"这次检查没做成"（<see cref="ApiException"/>）外不吞异常。</summary>
    public async Task<UpdateCycleOutcome> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        // ① 读设置。没有 settings.json 就是没注册过 —— 连"要连哪个服务器"都不知道，谈不上下载。
        var settings = _store.Load();
        if (settings is null)
        {
            return UpdateCycleOutcome.NotEnrolled(
                $"未注册：没有 {_store.SettingsFilePath}（本机尚未完成首次运行）。本次不构造 ApiClient、不发任何请求");
        }

        // ② 地址。空白与"不是合法 http/https"都归"配置不可用"（退出码 2），见证据 §取舍 2。
        if (string.IsNullOrWhiteSpace(settings.ServerUrl))
        {
            return UpdateCycleOutcome.NotEnrolled(
                $"未注册：{_store.SettingsFilePath} 里没有服务器地址。本次不构造 ApiClient、不发任何请求");
        }

        Uri baseAddress;
        try
        {
            baseAddress = ApiClient.ParseBaseAddress(settings.ServerUrl);
        }
        catch (ArgumentException ex)
        {
            return UpdateCycleOutcome.NotEnrolled(
                $"未注册：{_store.SettingsFilePath} 里的服务器地址不可用（{ex.Message}）；请重跑首次运行把它改对。本次不发任何请求");
        }

        // ③ 令牌。解不开（换机/密文损坏）与"没有"同一种处理：让人重新 enroll，而不是匿名发请求被 401。
        //    这一步刻意排在最后：它要真解一次 DPAPI，而前两步能挡掉的配置根本不值得解。
        var token = _store.LoadDeviceToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            return UpdateCycleOutcome.NotEnrolled(
                $"未注册：读不到设备令牌（{_store.SettingsFilePath} 里的令牌缺失或无法解密，换机/密文损坏都会这样）；请重跑首次运行。本次不构造 ApiClient、不发任何请求");
        }

        // ④ 到这里才装配会话 —— AC2 的可判定点：未注册时 _sessionFactory 一次都不会被调用。
        using var session = _sessionFactory(baseAddress, token);

        try
        {
            var install = await session.InstallAsync(cancellationToken).ConfigureAwait(false);
            return UpdateCycleOutcome.FromInstall(install);
        }
        catch (ApiException ex)
        {
            // ProgramInstallService 把"这次检查没做成"留给调用方定策略（见它的类注释），
            // 本票就是那个调用方：既不许报成 0（计划任务会以为一切正常），也不许伪造成安装失败结局。
            return UpdateCycleOutcome.CheckFailed(
                $"本次检查未完成（服务端不可用或响应不可解析，可稍后重试）：{ex.Message}");
        }
    }

    /// <summary>
    /// 生产装配（只在"已注册"之后才会被调用）：
    /// 带令牌的 <see cref="ApiClient"/> + 同一个令牌的下载器 + 既有安装编排。
    /// 下载器是 T4 的 <see cref="HttpProgramPackageSource"/> —— <c>Api/**</c> 没有下载方法，且它是只读区。
    /// </summary>
    public static UpdateSession CreateProductionSession(Uri baseAddress, string deviceToken)
    {
        var api = new ApiClient(baseAddress, deviceToken);
        var source = new HttpProgramPackageSource(baseAddress, deviceToken);

        var service = new ProgramInstallService(
            InstalledVersionProbe.CreateDefault(),
            new ProgramPackageCache(new InstallerCache(), source),
            new N1mmProcessChecker(),
            new ProcessInstallerRunner());

        return new UpdateSession(
            cancellationToken => service.EnsureRecommendedInstalledAsync(api, cancellationToken),
            dispose: () =>
            {
                source.Dispose();
                api.Dispose();
            });
    }
}
