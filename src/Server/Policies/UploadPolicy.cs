using ClubN1MM.Server.Data;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Policies;

/// <summary>
/// 上传权限的**唯一**判据（D2/D3 + SPEC §2 权限矩阵）。
/// 放在一处是为了让"谁能上传"这个问题永远只有一个答案：
/// 管理员恒可传；其他设备必须同时满足"全局通道开着"和"该设备被授予 can_upload"。
/// </summary>
public static class UploadPolicy
{
    public static bool CanUpload(Device device, bool uploadsEnabled) =>
        device.Role == DeviceRole.Admin || (uploadsEnabled && device.CanUpload);
}
