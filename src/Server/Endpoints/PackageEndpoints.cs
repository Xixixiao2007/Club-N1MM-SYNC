using System.Text.Json;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Policies;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Endpoints;

/// <summary>
/// <c>POST /api/packages</c>（上传，按 sha256 幂等）与
/// <c>GET /api/packages/{id}/download</c>（二进制流，支持 Range）。
/// </summary>
public static class PackageEndpoints
{
    public const string UploadAuditAction = "package.upload";

    private const string OctetStream = "application/octet-stream";

    public static IEndpointRouteBuilder MapPackageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/packages", Upload).AddEndpointFilter<RequireDeviceFilter>();
        app.MapGet("/api/packages/{id:guid}/download", Download).AddEndpointFilter<RequireDeviceFilter>();
        return app;
    }

    private static async Task<IResult> Upload(
        HttpContext http,
        PackageRepository packages,
        SettingsRepository settings,
        BlobStore blobs,
        AuditRepository audit,
        SqliteDatabase database,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var device = http.GetDevice();

        // 先判权限再读请求体：没权限的人不该有机会把字节传上来（D2/D3）
        if (!UploadPolicy.CanUpload(device, settings.UploadsEnabled))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!http.Request.HasFormContentType)
        {
            return Results.BadRequest(new { error = "请求必须是 multipart/form-data" });
        }

        var form = await http.Request.ReadFormAsync(cancellationToken);

        if (!TryParseKind(form["kind"].ToString(), out var kind))
        {
            return Results.BadRequest(new { error = "kind 必须是 program / data / config" });
        }

        var version = form["version"].ToString().Trim();
        if (version.Length == 0)
        {
            return Results.BadRequest(new { error = "version 不能为空" });
        }

        var file = form.Files["file"] ?? form.Files.FirstOrDefault();
        if (file is null || file.Length == 0)
        {
            return Results.BadRequest(new { error = "缺少文件字段 file" });
        }

        var notes = form["notes"].ToString();
        var now = clock.GetUtcNow();

        await using var stream = file.OpenReadStream();
        var (sha256, size) = await blobs.SaveAsync(stream, cancellationToken);

        Package? inserted = null;
        var duplicate = false;

        database.WithTransaction(() =>
        {
            var existing = packages.FindBySha256(sha256);
            if (existing is not null)
            {
                duplicate = true;
                inserted = existing;
                return;
            }

            inserted = packages.Insert(
                kind,
                version,
                sha256,
                size,
                Path.GetFileName(file.FileName),
                string.IsNullOrWhiteSpace(notes) ? null : notes,
                device.Id,
                now);
        });

        var package = inserted!;

        // AC9：每次上传都落一条审计（含重复上传，payload 里标明 duplicate）
        audit.Append(
            device.Id,
            UploadAuditAction,
            JsonSerializer.Serialize(
                new
                {
                    id = package.Id,
                    kind = package.Kind,
                    version = package.Version,
                    sha256 = package.Sha256,
                    size = package.Size,
                    duplicate,
                },
                ClubJson.Options),
            now);

        return Results.Ok(new UploadResponse(package.Id, package.Sha256));
    }

    private static IResult Download(Guid id, PackageRepository packages, BlobStore blobs)
    {
        var package = packages.FindById(id);
        if (package is null)
        {
            return Results.NotFound(new { error = "包不存在" });
        }

        var path = blobs.PathFor(package.Sha256);
        if (!File.Exists(path))
        {
            // 元数据在、字节不在：明确报错而不是给出损坏的包
            return Results.Problem($"包体文件缺失：{package.Sha256}", statusCode: StatusCodes.Status500InternalServerError);
        }

        // enableRangeProcessing 由框架实现 Range 语义（206 + Content-Range）
        return Results.File(path, OctetStream, package.Filename, enableRangeProcessing: true);
    }

    internal static bool TryParseKind(string? text, out PackageKind kind)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "program":
                kind = PackageKind.Program;
                return true;
            case "data":
                kind = PackageKind.Data;
                return true;
            case "config":
                kind = PackageKind.Config;
                return true;
            default:
                kind = PackageKind.Program;
                return false;
        }
    }
}
