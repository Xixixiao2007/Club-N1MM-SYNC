using System.Text.Json;
using System.Text.Json.Serialization;
using ClubN1MM.Server.Bootstrap;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Endpoints;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server;

/// <summary>
/// 服务端装配点。<c>Program</c>（生产）与集成测试共用同一个 <see cref="Build"/>，
/// 以免"测试跑的不是真东西"。
/// </summary>
public static class ServerApp
{
    /// <summary>生产入口：装配 + 运行到进程被停止。</summary>
    public static async Task<int> RunAsync(string[] args)
    {
        var app = Build(args);
        await app.RunAsync();
        return 0;
    }

    /// <summary>
    /// 装配应用。<paramref name="configure"/> 供测试在 build 之前替换/追加服务。
    /// </summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        // SPEC §4 的契约是 snake_case 字段 + camelCase 枚举名，与 ClubJson 保持唯一出处。
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            options.SerializerOptions.PropertyNameCaseInsensitive = false;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        });

        var serverOptions = ServerOptions.FromConfiguration(builder.Configuration);
        Directory.CreateDirectory(serverOptions.DataDir);
        Directory.CreateDirectory(Path.Combine(serverOptions.DataDir, "blobs"));

        var database = SqliteDatabase.Open(serverOptions.DatabasePath);
        Schema.Apply(database);

        builder.Services.AddSingleton(serverOptions);
        builder.Services.AddSingleton(database);
        builder.Services.AddSingleton(new BlobStore(serverOptions.DataDir));
        builder.Services.AddSingleton<DeviceRepository>();
        builder.Services.AddSingleton<InviteRepository>();
        builder.Services.AddSingleton<PackageRepository>();
        builder.Services.AddSingleton<SettingsRepository>();
        builder.Services.AddSingleton<AuditRepository>();
        builder.Services.AddSingleton(TimeProvider.System);

        configure?.Invoke(builder);

        var app = builder.Build();

        // AC1：首次启动必须给出管理员邀请码，否则无从引导第一个管理员
        AdminBootstrap.EnsureAdminInvite(
            app.Services.GetRequiredService<DeviceRepository>(),
            app.Services.GetRequiredService<InviteRepository>(),
            serverOptions.AdminInviteCode,
            serverOptions.AdminInviteTtl,
            app.Services.GetRequiredService<TimeProvider>().GetUtcNow(),
            Console.Out);

        app.MapEnrollEndpoints();
        app.MapStateEndpoints();
        app.MapPackageEndpoints();
        app.MapAdminEndpoints();

        return app;
    }
}
