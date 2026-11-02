using ClubN1MM.Client.Api;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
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
/// </summary>
public sealed class EnrollmentService
{
    private readonly ClientSettingsStore _store;
    private readonly InstalledVersionProbe _probe;
    private readonly Func<string> _machineName;
    private readonly Func<Uri, ApiClient> _apiClientFactory;

    public EnrollmentService(
        ClientSettingsStore store,
        InstalledVersionProbe probe,
        Func<string>? machineName = null,
        Func<Uri, ApiClient>? apiClientFactory = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(probe);

        _store = store;
        _probe = probe;
        _machineName = machineName ?? (static () => Environment.MachineName);
        _apiClientFactory = apiClientFactory ?? (static uri => new ApiClient(uri));
    }

    /// <summary>生产装配：临时/默认目录 + DPAPI + SPEC §5.3 的两条版本路径。</summary>
    public static EnrollmentService CreateDefault(ClientSettingsStore? store = null)
        => new(
            store ?? new ClientSettingsStore(new DpapiTokenProtector()),
            InstalledVersionProbe.CreateDefault());

    /// <summary>本机是否已完成过首次运行（决定是否还要弹首次运行 UI）。</summary>
    public bool IsEnrolled() => _store.Exists;

    /// <summary>
    /// 完成 enroll 并落地身份。失败（地址非法 / 邀请码被拒 / 网络不可达）时**不写任何本地文件**，
    /// 异常原样上抛（<see cref="ApiException"/> / <see cref="ArgumentException"/>）。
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

        return new EnrollmentOutcome(settings, _probe.Probe());
    }
}
