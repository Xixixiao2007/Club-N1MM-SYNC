using ClubN1MM.Server.Data;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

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
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();

        var program = packages.GetPointer(PackageKind.Program);
        var data = packages.GetPointer(PackageKind.Data);
        var configs = packages.ListByKind(PackageKind.Config, PackageState.Published);

        var state = new CompositionState(
            Program: program is null
                ? null
                : new PackageRef(program.Id, program.Version, program.Sha256, program.Size),
            Data: data is null
                ? null
                // 数据包的多文件清单（files[]）本票不做，先给空数组，见 .scratch/plans/T2.md §4
                : new DataPackageRef(data.Id, data.Version, data.Sha256, data.Size, Array.Empty<string>()),
            Configs: configs
                .Select(package => new ConfigOption(package.Id, package.Version, package.Filename, package.Sha256))
                .ToList(),
            // 冻结判定属 T6（含 D13 未决的周末默认值），本票不评估，恒为 null
            Freeze: null,
            UploadsEnabled: settings.UploadsEnabled,
            ServerTimeUtc: now);

        return Results.Ok(state);
    }
}
