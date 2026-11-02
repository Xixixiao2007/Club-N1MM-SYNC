using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Versioning;

namespace ClubN1MM.Client.Enrollment;

/// <summary>首次运行的结果：身份已落地 + 本机版本探测结论（两者都要给 UI 用）。</summary>
public sealed record EnrollmentOutcome(ClientSettings Settings, InstalledVersionResult LocalVersion);
