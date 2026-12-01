using ClubN1MM.Client.Api;
using ClubN1MM.Client.Config;
using ClubN1MM.Client.Data;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Versioning;

namespace ClubN1MM.Client.Update;

/// <summary>
/// 「检查并安装推荐版」的<b>一次性</b>编排（T12 AC1）。
///
/// 这个类只做四件事，且顺序不可换：
/// ① 读本机设置；未注册就**原地早退**（AC2：不构造 ApiClient、不发 HTTP）；
/// ② 已注册才经工厂构造一套 <see cref="UpdateSession"/>（带令牌的 ApiClient + 安装编排）；
/// ③ 调既有的 <see cref="ProgramInstallService.EnsureRecommendedInstalledAsync"/>，把结局翻译出来；
/// ④ **C14**：配置落地 → 数据落地（各自独立记录结局，任一步失败不阻断下一步）。
///
/// **它不含任何安装判定**：冻结门禁（T6）、"本机已是最新"、D12 不自动降级、并发单飞
/// 全都在 <see cref="ProgramInstallService"/> 里，这里连版本号都不碰。
///
/// <para><b>C14 / D21 —— 冻结边界是结构性的</b>：本类**没有**任何 <c>Freeze</c> 分支。
/// 冻结的判定只有一份（在 <see cref="ProgramInstallService"/> 里），它让安装那一段返回
/// <c>Skipped/Frozen</c> 之后，下面两步照常执行 —— "冻结只停装版本"因此不依赖谁记得跳过。</para>
///
/// 刻意**不做**的事（D8 未决：「常驻托盘 vs 仅计划任务」）：不注册计划任务、不起定时器、
/// 不加托盘、不做开机自启。本类只提供"跑一次"的能力，两种驱动模型都能接。
///
/// <para><b>T14 C8：HTTP 连接池归本类持有。</b>生产装配原来是每周期 <c>new</c> 两条
/// <see cref="System.Net.Http.HttpClient"/>（<see cref="ApiClient"/> 一条、下载器一条）——
/// 一次性 <c>--check</c> 无所谓，接常驻驱动就会把端口/句柄耗在 TIME_WAIT 上。
/// 现在改由本类懒创建一个、跨周期复用、<see cref="Dispose"/> 时释放一次；
/// <see cref="ApiClient"/> 与 <see cref="HttpProgramPackageSource"/> 都支持外部注入且**不接管**它的生命周期
/// （两者的 <c>_ownsHttpClient</c> 分支），所以所有权在这里是对齐的。</para>
/// </summary>
public sealed class UpdateCycle : IDisposable
{
    private readonly ClientSettingsStore _store;
    private readonly UpdateSessionFactory _sessionFactory;
    private readonly Func<HttpClient> _httpClientFactory;

    /// <summary>懒创建一次、跨周期复用；<see cref="Dispose"/> 时释放并把引用清掉。</summary>
    private HttpClient? _httpClient;

    private bool _disposed;

    /// <param name="store">本机设置与令牌的出处（生产是 <c>%LOCALAPPDATA%\ClubN1MM</c>）。</param>
    /// <param name="sessionFactory">会话装配工厂；省略即生产装配 <see cref="CreateProductionSession"/>。</param>
    /// <param name="httpClientFactory">
    /// 生产装配要用的 <see cref="HttpClient"/> 从哪来；省略即本类自建（带 <see cref="ApiClient.DefaultTimeout"/>）。
    /// 只有走到"装配会话"那一步才会真的被调用一次 —— 未注册的路径仍然零 HTTP、零连接池。
    /// </param>
    public UpdateCycle(
        ClientSettingsStore store,
        UpdateSessionFactory? sessionFactory = null,
        Func<HttpClient>? httpClientFactory = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _httpClientFactory = httpClientFactory ?? CreateDefaultHttpClient;

        // 默认装配闭包捕获的是本类的 Http（懒创建），而不是一个固定实例：
        // 未走到装配就不建连接池，走到了就复用同一个。
        _sessionFactory = sessionFactory
                          ?? ((baseAddress, token) => CreateProductionSession(baseAddress, token, Http));
    }

    /// <summary>本周期共用的 HttpClient（懒创建；同一实例跨周期复用）。</summary>
    private HttpClient Http => _httpClient ??= _httpClientFactory();

    /// <summary>生产装配：DPAPI 保护器 + SPEC §5.2 的默认目录。</summary>
    public static UpdateCycle CreateDefault(ClientSettingsStore? store = null)
        => new(store ?? new ClientSettingsStore(new DpapiTokenProtector()));

    /// <summary>释放本周期持有的 HTTP 连接池（幂等）。</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _httpClient?.Dispose();
        _httpClient = null;
    }

    /// <summary>生产默认的 HttpClient：超时与 <see cref="ApiClient"/> 的默认值一致，避免两条路径行为不同。</summary>
    private static HttpClient CreateDefaultHttpClient() => new() { Timeout = ApiClient.DefaultTimeout };

    /// <summary>跑一次完整周期。除"这次检查没做成"（<see cref="ApiException"/>）外不吞异常。</summary>
    public async Task<UpdateCycleOutcome> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        // ① 读设置。没有 settings.json 就是没注册过 —— 连"要连哪个服务器"都不知道，谈不上下载。
        //    T14 C7：「文件不存在」与「文件在但读不出来」必须给**不同**的可读原因。文件明明在却报
        //    "没有 settings.json"，会把人引去查"是不是没装过"，方向完全错。
        //    两者的退出码相同（NotEnrolled → 2，T12 的语义一个字不动），差别只在不新增的措辞与下一步动作。
        var loaded = _store.LoadWithStatus();

        if (loaded.Status == SettingsLoadStatus.Missing)
        {
            return UpdateCycleOutcome.NotEnrolled(
                $"未注册：没有 {_store.SettingsFilePath}（本机尚未完成首次运行）。本次不构造 ApiClient、不发任何请求");
        }

        if (loaded.Status == SettingsLoadStatus.Corrupt)
        {
            return UpdateCycleOutcome.NotEnrolled(
                $"配置损坏：{loaded.Detail}；文件在但读不出来，请重跑首次运行重建配置。本次不构造 ApiClient、不发任何请求");
        }

        var settings = loaded.Settings!;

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

        // ③ 令牌。解不开（换机/密文损坏）与"没有"同一种处置：让人重新 enroll，而不是匿名发请求被 401。
        //    但 T14 C7 要求这两件事**说清楚是哪一种** —— "还没登记"与"登记过但这个密文本机解不开"
        //    对运维意味着完全不同的下一步。这一步刻意排在最后：它要真解一次 DPAPI，
        //    而前两步能挡掉的配置根本不值得解。
        var tokenResult = _store.LoadDeviceTokenWithStatus();

        if (tokenResult.Status == DeviceTokenLoadStatus.Corrupt)
        {
            return UpdateCycleOutcome.NotEnrolled(
                $"配置损坏：{tokenResult.Detail}；请重跑首次运行重新登记。本次不构造 ApiClient、不发任何请求");
        }

        if (tokenResult.Status != DeviceTokenLoadStatus.Ok || string.IsNullOrWhiteSpace(tokenResult.Token))
        {
            return UpdateCycleOutcome.NotEnrolled(
                $"未注册：读不到设备令牌（{_store.SettingsFilePath} 里没有令牌）；请重跑首次运行。本次不构造 ApiClient、不发任何请求");
        }

        var token = tokenResult.Token!;

        // ④ 到这里才装配会话 —— AC2 的可判定点：未注册时 _sessionFactory 一次都不会被调用。
        using var session = _sessionFactory(baseAddress, token);

        // ⑤ 程序版本检查（既有逻辑一字不动：冻结/已最新/降级全在 ProgramInstallService 里）。
        ProgramInstallOutcome install;
        try
        {
            install = await session.InstallAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ApiException ex)
        {
            // ProgramInstallService 把"这次检查没做成"留给调用方定策略（见它的类注释），
            // 本票就是那个调用方：既不许报成 0（计划任务会以为一切正常），也不许伪造成安装失败结局。
            return UpdateCycleOutcome.CheckFailed(
                $"本次检查未完成（服务端不可用或响应不可解析，可稍后重试）：{ex.Message}");
        }

        // ⑥ C14：配置落地 → 数据落地。**N1MM 的冻结窗口不影响这两步**（D21：冻结只停装版本），
        //    所以这里没有任何 freeze 分支 —— "照常执行"是结构性的，不是靠记得跳过。
        //    任一步给出失败结局都不阻断下一步（AC1：每步结局独立记录）。
        var config = await RunConfigStepAsync(session, settings, cancellationToken).ConfigureAwait(false);
        var data = await RunDataStepAsync(session, cancellationToken).ConfigureAwait(false);

        return UpdateCycleOutcome.FromInstall(install, config, data);
    }

    /// <summary>
    /// 配置落地这一步（C14 AC3）。判定树就是 AC3 的顺序：
    /// <list type="number">
    ///   <item>设置里没有选中配置包 → <c>Skipped</c>，**不调用服务、不发任何 HTTP**（"零次下载"的可判定点）；</item>
    ///   <item>会话没装配这一步（只可能是测试替身）→ <c>NotWired</c>，不谎报成"没有配置包"；</item>
    ///   <item>否则交给会话 —— 选中的包是否还在服务器清单里，由实现方按 <c>/api/state</c> 判（不在 → 已下架）。</item>
    /// </list>
    /// </summary>
    private static async Task<ConfigStepOutcome> RunConfigStepAsync(
        UpdateSession session,
        ClientSettings settings,
        CancellationToken cancellationToken)
    {
        if (settings.SelectedConfigPackageId is not { } selectedPackageId)
        {
            return ConfigStepOutcome.NotRun(
                UpdateStepSkipReason.Skipped,
                "config: skipped(no-selection)");
        }

        if (!session.HasConfigStep)
        {
            return ConfigStepOutcome.NotRun(
                UpdateStepSkipReason.NotWired,
                "config: skipped(not-wired)；本会话没有装配配置落地这一步（生产装配永远提供）");
        }

        return await session.ApplyConfigAsync(selectedPackageId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>数据落地这一步（C14）。数据包没有"选中"一说 —— 服务器下发哪一代就对齐哪一代。</summary>
    private static async Task<DataStepOutcome> RunDataStepAsync(
        UpdateSession session,
        CancellationToken cancellationToken)
    {
        if (!session.HasDataStep)
        {
            return DataStepOutcome.NotRun(
                UpdateStepSkipReason.NotWired,
                "data: skipped(not-wired)；本会话没有装配数据落地这一步（生产装配永远提供）");
        }

        return await session.ApplyDataAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 生产装配（只在"已注册"之后才会被调用）：
    /// 带令牌的 <see cref="ApiClient"/> + 同一个令牌的下载器 + 既有安装编排 + C14 的两步接线。
    /// 下载器是 T4 的 <see cref="HttpProgramPackageSource"/> —— <c>Api/**</c> 没有下载方法，且它是只读区。
    ///
    /// <para><paramref name="httpClient"/> 由 <see cref="UpdateCycle"/> 传来**共用**（T14 C8）：
    /// 两者都实现"外部注入的不归我处置"，所以会话销毁不会顺手关掉这个共享连接池。
    /// 省略它（直接调本方法）时行为与 T12 一致：各自 <c>new</c> 一条。</para>
    ///
    /// <para><b>C14</b>：配置/数据两步经 <see cref="ConfigDataSteps"/> 接到<b>同一个</b>
    /// <see cref="ApiClient"/> 上 —— 令牌与地址只装配一次，三处（检查/配置/数据）看到的服务器是同一台。
    /// 判重器与目录定位器也各只建一份：它们没有状态，共享不会串味。</para>
    /// </summary>
    public static UpdateSession CreateProductionSession(Uri baseAddress, string deviceToken, HttpClient? httpClient = null)
    {
        var api = new ApiClient(baseAddress, deviceToken, httpClient);
        var source = new HttpProgramPackageSource(baseAddress, deviceToken, httpClient);

        var processChecker = new N1mmProcessChecker();
        var userDirectoryLocator = new N1mmUserDirectoryLocator();

        var service = new ProgramInstallService(
            InstalledVersionProbe.CreateDefault(),
            new ProgramPackageCache(new InstallerCache(), source),
            processChecker,
            new ProcessInstallerRunner());

        var synthesis = new ConfigSynthesisService(processChecker, userDirectoryLocator, PhysicalConfigFileSystem.Instance);
        var steps = new ConfigDataSteps(
            api,
            new ConfigApplyService(api, synthesis, processChecker, userDirectoryLocator),
            new DataPackageApplyService(api, userDirectoryLocator, PhysicalDataFileSystem.Instance));

        return new UpdateSession(
            cancellationToken => service.EnsureRecommendedInstalledAsync(api, cancellationToken),
            dispose: () =>
            {
                source.Dispose();
                api.Dispose();
            },
            applyConfig: steps.ApplyConfigAsync,
            applyData: steps.ApplyDataAsync);
    }
}
