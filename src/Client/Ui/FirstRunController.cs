using ClubN1MM.Client.Api;
using ClubN1MM.Client.Enrollment;

namespace ClubN1MM.Client.Ui;

/// <summary>首次运行提交的结果，UI 只负责显示。</summary>
public sealed record FirstRunResult(bool Success, string Message, EnrollmentOutcome? Outcome);

/// <summary>
/// 首次运行表单的**无 UI 控制器**（SPEC §5.2）。
///
/// 把"提交后该告诉用户什么"从 WinForms 里拆出来，是为了这段文案能被自动测到：
/// AC3 要求未安装时**明确**说"未安装"，这句话就是产品行为的一部分，
/// 不该只存在于一个点不到的事件处理器里。
/// </summary>
public sealed class FirstRunController
{
    private readonly EnrollmentService _service;

    public FirstRunController(EnrollmentService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
    }

    public async Task<FirstRunResult> SubmitAsync(
        string serverUrl,
        string inviteCode,
        CancellationToken cancellationToken = default)
    {
        EnrollmentOutcome outcome;
        try
        {
            outcome = await _service.EnrollAsync(serverUrl, inviteCode, cancellationToken);
        }
        catch (ArgumentException ex)
        {
            return new FirstRunResult(false, $"输入有误：{ex.Message}", null);
        }
        catch (ApiException ex)
        {
            var detail = string.IsNullOrWhiteSpace(ex.ResponseBody) ? string.Empty : $"（{ex.ResponseBody}）";
            return new FirstRunResult(false, $"加入失败：{ex.Message}{detail}", null);
        }

        return new FirstRunResult(true, SuccessMessage(outcome), outcome);
    }

    /// <summary>成功文案。未安装时明确告知，并指向"先装一次官方版" —— 绝不静默安装（AC3）。</summary>
    public static string SuccessMessage(EnrollmentOutcome outcome)
    {
        var head = $"已加入俱乐部（设备 {outcome.Settings.DeviceId}）。";

        var version = outcome.LocalVersion;
        if (version.IsInstalled)
        {
            return $"{head}本机 N1MM 版本：{version.Version}（来源：{version.SourceName}）。";
        }

        return $"{head}本机 N1MM 未安装：{version.Describe()}。" +
               "请先手动安装一次 N1MM Logger+ 官方安装包，装好后再回来重新检测。";
    }
}
