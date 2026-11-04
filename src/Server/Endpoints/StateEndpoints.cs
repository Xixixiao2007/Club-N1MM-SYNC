using ClubN1MM.Server.Data;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;
using ClubN1MM.Shared.Freeze;

namespace ClubN1MM.Server.Endpoints;

/// <summary>
/// <c>GET /api/state</c>：客户端要的"当前应有的三份组合状态"（SPEC §3.2）。
/// </summary>
public static class StateEndpoints
{
    public static IEndpointRouteBuilder MapStateEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/state", Handle).AddEndpointFilter<RequireDeviceFilter>();
        return app;
    }

    private static IResult Handle(
        PackageRepository packages,
        SettingsRepository settings,
        ISqliteEngine database,
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();

        var program = packages.GetPointer(PackageKind.Program);
        var data = packages.GetPointer(PackageKind.Data);
        var configs = packages.ListByKind(PackageKind.Config, PackageState.Published);

        // T6 AC3：冻结**只在这里判定**（服务器侧）。窗口来源二合一：
        // ① 管理员设的 freeze_windows（复用 AdminFreezeWindowStore 的读法，不复制 SQL —— 本票不改那个文件）；
        // ② 周末窗口（周五 10:00 → 周一 12:00 UTC），由 weekend_freeze_enabled 开关控制（D13，默认开）。
        // 客户端只消费结果，不读本地时钟，所以客户端时钟偏 10 分钟也不改变判定。
        var freeze = FreezeEvaluator.Evaluate(
            now,
            settings.WeekendFreezeEnabled,
            new AdminFreezeWindowStore(database)
                .List()
                .Select(window => (window.StartUtc, window.EndUtc))
                .ToList());

        var state = new CompositionState(
            Program: program is null
                ? null
                : new PackageRef(program.Id, program.Version, program.Sha256, program.Size),
            Data: data is null
                ? null
                // T11 AC4：files[] 必须描述**被 pin 的这一代**（package_files），不能从 data_sources 的实时行派生 ——
                // 否则刷新出新一代后，指针说 P、清单说 P2，客户端会装错字节（与 AC5 同一类错位）。
                // 格式 `<filename> <sha256>` 是**暂定**契约：多文件如何打成一个下载单元另开票。
                // C1：该票已收敛 —— 每项是 {filename, sha256} 的结构化对象（逐文件下载契约）。
                : new DataPackageRef(
                    data.Id,
                    data.Version,
                    data.Sha256,
                    data.Size,
                    packages.ListFiles(data.Id)
                        .Select(file => new PackageFileInfo(file.Filename, file.Sha256))
                        .ToList()),
            Configs: configs
                .Select(package => new ConfigOption(package.Id, package.Version, package.Filename, package.Sha256))
                .ToList(),
            Freeze: freeze,
            UploadsEnabled: settings.UploadsEnabled,
            ServerTimeUtc: now);

        return Results.Ok(state);
    }
}
