using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Update;
using ClubN1MM.Client.Versioning;

namespace ClubN1MM.Client.Enrollment;

/// <summary>
/// 首次运行的结果：身份已落地 + 本机版本探测结论（两者都要给 UI 用）。
/// </summary>
/// <param name="Settings">已落盘的身份设置。</param>
/// <param name="LocalVersion">本机 N1MM 版本探测结论。</param>
/// <param name="TaskRegistration">
/// T15 AC2：enroll 成功后自动注册计划任务的结局（<c>null</c> = 本次没接线/没注册）。
/// 注册失败**不算** enroll 失败（<see cref="EnrollmentService.EnrollAsync"/> 不会因此抛），
/// 但结论必须可读 —— 这就是那条"可读消息"的载体
/// （<see cref="ScheduledTaskResult.Outcome"/> + <see cref="ScheduledTaskResult.Message"/>）。
/// 末位可选参数：既有构造点（服务内唯一一处）一字不改。
/// </param>
public sealed record EnrollmentOutcome(
    ClientSettings Settings,
    InstalledVersionResult LocalVersion,
    ScheduledTaskResult? TaskRegistration = null);
