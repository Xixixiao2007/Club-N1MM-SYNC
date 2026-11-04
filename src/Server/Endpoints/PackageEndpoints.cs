using System.Text.Json;
using ClubN1MM.Server.Data;
using ClubN1MM.Server.Policies;
using ClubN1MM.Server.Security;
using ClubN1MM.Shared;

namespace ClubN1MM.Server.Endpoints;

/// <summary>
/// <c>POST /api/packages</c>（上传，按 sha256 幂等）、
/// <c>GET /api/packages/{id}/download</c>（单文件包的二进制流，支持 Range），
/// 以及数据包（多文件分发单元）的逐文件契约：
/// <c>GET /api/packages/{id}/files</c>（清单）与 <c>GET /api/packages/{id}/files/{sha256}</c>（成员字节，支持 Range）。
/// </summary>
public static class PackageEndpoints
{
    public const string UploadAuditAction = "package.upload";

    private const string OctetStream = "application/octet-stream";

    public static IEndpointRouteBuilder MapPackageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/packages", Upload).AddEndpointFilter<RequireDeviceFilter>();
        app.MapGet("/api/packages/{id:guid}/download", Download).AddEndpointFilter<RequireDeviceFilter>();
        app.MapGet("/api/packages/{id:guid}/files", ListFiles).AddEndpointFilter<RequireDeviceFilter>();
        app.MapGet("/api/packages/{id:guid}/files/{sha256}", DownloadMember).AddEndpointFilter<RequireDeviceFilter>();
        return app;
    }

    private static async Task<IResult> Upload(
        HttpContext http,
        PackageRepository packages,
        SettingsRepository settings,
        BlobStore blobs,
        AuditRepository audit,
        ISqliteEngine database,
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

        // C1：数据包的 sha256 是**单元摘要**（对两份文件的 filename:sha256 做域分隔哈希），
        // blobs/ 里从来没有这个名字的文件 —— 拿它去 PathFor 必然 500「包体文件缺失」，
        // 而这是误导：包体没缺失，是"这个包里没有单一 blob"。
        // 所以这里 409 并把调用方指向逐文件端点；program / config 是单一字节流，走下面的原路径（一字不变）。
        if (package.Kind == PackageKind.Data)
        {
            return Results.Json(
                new
                {
                    error = "数据包是多文件分发单元，没有单一包体；"
                            + "清单见 /api/packages/{id}/files，字节按 sha256 从 /api/packages/{id}/files/{sha256} 逐个下载",
                },
                statusCode: StatusCodes.Status409Conflict);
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

    /// <summary>
    /// 清单：该包的 <c>package_files</c> 行（按 filename 稳定排序）。
    /// 非数据包没有清单行 → 空数组（不是错误）；包不存在 → 404。
    /// </summary>
    private static IResult ListFiles(Guid id, PackageRepository packages)
    {
        var package = packages.FindById(id);
        if (package is null)
        {
            return Results.NotFound(new { error = "包不存在" });
        }

        // 清单来自 package_files（跟着包走），所以 pin 到旧一代后给出的仍是那一代的两个 sha256
        return Results.Ok(
            packages.ListFiles(id)
                .Select(file => new PackageFileInfo(file.Filename, file.Sha256))
                .ToList());
    }

    /// <summary>
    /// 成员字节（AC2）。**成员校验是安全边界**：不校验等于把 blobs 目录暴露成"知道 sha256 就能读"。
    /// </summary>
    private static IResult DownloadMember(Guid id, string sha256, PackageRepository packages, BlobStore blobs)
    {
        // 形状校验先于任何查询：不是 sha256 的路径段没有资格当查询键（既不查库也不碰盘）。
        if (!IsCanonicalSha256(sha256))
        {
            return Results.NotFound(new { error = "sha256 必须是 64 位小写十六进制" });
        }

        var package = packages.FindById(id);
        if (package is null)
        {
            return Results.NotFound(new { error = "包不存在" });
        }

        // 只有"本包清单里的成员"才允许读：精确匹配（清单一律发规范小写形式，宽容会让同一个 blob 有两个 URL）
        var member = packages.ListFiles(id)
            .FirstOrDefault(file => string.Equals(file.Sha256, sha256, StringComparison.Ordinal));
        if (member is null)
        {
            return Results.NotFound(new { error = "该 sha256 不是这个包的成员" });
        }

        // 落盘路径一律用库里那一行的 sha256 —— 调用方字符串永远不参与拼路径。
        var path = blobs.PathFor(member.Sha256);
        if (!File.Exists(path))
        {
            // 清单说成员在、字节不在：真的不一致，要响亮
            return Results.Problem($"包体文件缺失：{member.Sha256}", statusCode: StatusCodes.Status500InternalServerError);
        }

        return Results.File(path, OctetStream, member.Filename, enableRangeProcessing: true);
    }

    /// <summary>规范 sha256 = 64 位小写十六进制（与上传落库 / <c>BlobStore.PathFor</c> 的写法一致）。</summary>
    private static bool IsCanonicalSha256(string? text)
    {
        if (text is null || text.Length != 64)
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!(c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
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
