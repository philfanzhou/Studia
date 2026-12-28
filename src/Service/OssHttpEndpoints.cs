using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Service.Dtos;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// OSS 代理 HTTP 端点（2 个，由 gRPC 2 RPC 1:1 迁移）。
/// StageImage 改为 multipart/form-data 上传；GetPresignedUrl 保持 JSON body。
/// </summary>
public static partial class OssHttpEndpoints
{
    private const int MaxPromotePartIds = 9;
    private const int MaxAssignmentImagePaths = 100;
    private const int DefaultPresignedUrlExpirySeconds = 3600;
    private const string FullSize = "full";

    public static IEndpointRouteBuilder MapOssHttpEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/oss");

        group.MapPost("/stage-image", StageImage)
            .DisableAntiforgery();
        group.MapPost("/presigned-url", GetPresignedUrl);
        group.MapPost("/homework-images/promote", PromoteHomeworkImages);
        group.MapPost("/homework-images/delete", DeleteHomeworkImages);
        group.MapPost("/homework-assignment-images/promote", PromoteAssignmentImages);
        group.MapPost("/homework-assignment-images/delete", DeleteAssignmentImages);
        group.MapGet("/repractice/{homework:guid}/{student:guid}/{part:guid}", RepracticePage);
        group.MapGet("/homework-image-content", GetHomeworkImageContent);

        return app;
    }

    private static async Task<IResult> PromoteHomeworkImages(
        [FromBody] PromoteHomeworkImagesRequest request,
        IOssService ossService,
        ILoggerFactory loggerFactory) => await PromoteImages(request, ossService, loggerFactory, false);

    private static Task<IResult> PromoteAssignmentImages(PromoteHomeworkImagesRequest request,
        IOssService ossService, ILoggerFactory loggerFactory) => PromoteImages(request, ossService, loggerFactory, true);

    private static async Task<IResult> PromoteImages(PromoteHomeworkImagesRequest request,
        IOssService ossService, ILoggerFactory loggerFactory, bool assignment)
    {
        var logger = loggerFactory.CreateLogger("OssHttpEndpoints");
        if (!TryHomeworkIds(request.StudentId, request.HomeworkId, out var studentId, out var homeworkId))
            return StudentHttpResponse.BadRequest("studentId and homeworkId must be valid IDs");

        var partIds = (request.PartIds ?? new List<string>())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (partIds.Count == 0 || partIds.Count > MaxPromotePartIds
            || partIds.Any(value => !Guid.TryParseExact(value, "N", out _)))
            return StudentHttpResponse.BadRequest("partIds must contain 1 to 9 staging IDs");

        var createdPaths = new List<string>();
        var finalPaths = new List<string>();
        try
        {
            foreach (var partId in partIds)
            {
                var normalizedPartId = Guid.ParseExact(partId, "N").ToString("N");
                var sourcePath = $"uploads/staging/{normalizedPartId}/upload.jpg";
                var folder = assignment ? "homework_assignments" : "homework";
                var finalPath = $"uploads/{folder}/{homeworkId:D}/{studentId:D}/{normalizedPartId}.jpg";
                if (!await ossService.ObjectExistsAsync(finalPath).ConfigureAwait(false))
                {
                    if (!await ossService.ObjectExistsAsync(sourcePath).ConfigureAwait(false))
                        throw new InvalidOperationException($"Staging image does not exist: {normalizedPartId}");
                    await ossService.CopyObjectAsync(sourcePath, finalPath).ConfigureAwait(false);
                    createdPaths.Add(finalPath);
                }
                finalPaths.Add(finalPath);
            }

            foreach (var partId in assignment ? new List<string>() : partIds)
                await ossService.DeleteAsync($"uploads/staging/{Guid.ParseExact(partId, "N"):N}/upload.jpg").ConfigureAwait(false);

            return StudentHttpResponse.Ok(new HomeworkImagesResponse { Success = true, ImagePaths = finalPaths });
        }
        catch (Exception ex)
        {
            await ossService.DeleteManyAsync(createdPaths).ConfigureAwait(false);
            logger.LogWarning(ex, "Failed to promote homework images for homework {HomeworkId}", homeworkId);
            return StudentHttpResponse.BadRequest("One or more staged images could not be promoted");
        }
    }

    private static async Task<IResult> DeleteHomeworkImages(
        [FromBody] HomeworkImagesRequest request,
        IOssService ossService)
    {
        if (!TryHomeworkIds(request.StudentId, request.HomeworkId, out var studentId, out var homeworkId))
            return StudentHttpResponse.BadRequest("studentId and homeworkId must be valid IDs");

        var expectedPrefix = $"uploads/homework/{homeworkId:D}/{studentId:D}/";
        var paths = request.ImagePaths.Distinct(StringComparer.Ordinal).ToList();
        if (paths.Any(path => !path.StartsWith(expectedPrefix, StringComparison.Ordinal)))
            return StudentHttpResponse.BadRequest("imagePaths contain an invalid homework path");

        await ossService.DeleteManyAsync(paths).ConfigureAwait(false);
        return StudentHttpResponse.Ok();
    }

    private static async Task<IResult> DeleteAssignmentImages(
        HomeworkImagesRequest request, IOssService ossService)
    {
        if (!TryHomeworkIds(request.StudentId, request.HomeworkId, out var studentId, out var homeworkId))
            return StudentHttpResponse.BadRequest("Invalid homework or student ID");
        var prefix = $"uploads/homework_assignments/{homeworkId:D}/{studentId:D}/";
        var paths = request.ImagePaths?.Distinct(StringComparer.Ordinal).ToList();
        if (paths == null || paths.Count > MaxAssignmentImagePaths || paths.Any(path => path == null ||
            !System.Text.RegularExpressions.Regex.IsMatch(path,
                "^" + System.Text.RegularExpressions.Regex.Escape(prefix) + "[a-f0-9]{32}\\.jpg\\z")))
            return StudentHttpResponse.BadRequest("Invalid assignment image path");
        foreach (var path in paths)
        {
            // Delete every derived size explicitly: storage errors must not be mistaken for success.
            foreach (var thumbnail in ThumbnailHelper.GetAllThumbnailPaths(path))
                if (!await ossService.DeleteIfExistsAsync(thumbnail))
                    return StudentHttpResponse.Internal("Assignment thumbnail cleanup failed");
            if (!await ossService.DeleteIfExistsAsync(path))
                return StudentHttpResponse.Internal("Assignment image cleanup failed");
            // Assignment staging is retained for save retries; release it with its permanent copy.
            var stagingPath = $"uploads/staging/{Path.GetFileNameWithoutExtension(path)}/upload.jpg";
            foreach (var thumbnail in ThumbnailHelper.GetAllThumbnailPaths(stagingPath))
                if (!await ossService.DeleteIfExistsAsync(thumbnail))
                    return StudentHttpResponse.Internal("Assignment staging thumbnail cleanup failed");
            if (!await ossService.DeleteIfExistsAsync(stagingPath))
                return StudentHttpResponse.Internal("Assignment staging cleanup failed");
        }
        return StudentHttpResponse.Ok();
    }

    /// <summary>Parses the student and homework identifiers of an OSS request, rejecting missing or empty GUIDs.</summary>
    private static bool TryHomeworkIds(string studentId, string homeworkId, out Guid parsedStudentId, out Guid parsedHomeworkId)
    {
        parsedStudentId = Guid.Empty;
        parsedHomeworkId = Guid.Empty;
        return Guid.TryParse(studentId, out parsedStudentId) && parsedStudentId != Guid.Empty
            && Guid.TryParse(homeworkId, out parsedHomeworkId) && parsedHomeworkId != Guid.Empty;
    }

    private static async Task<IResult> GetHomeworkImageContent(
        [FromQuery] string objectPath, IOssService ossService, HttpContext http)
    {
        if (string.IsNullOrWhiteSpace(objectPath)
            || !objectPath.StartsWith("uploads/homework/", StringComparison.Ordinal)
            || objectPath.Contains("..", StringComparison.Ordinal))
            return Results.BadRequest();
        return await ReadJpegAsync(objectPath, ossService, http);
    }

    internal static async Task<IResult> ReadJpegAsync(string objectPath, IOssService ossService, HttpContext http)
    {
        if (ossService is IStreamingObjectReader reader)
        {
            var length = await reader.GetLengthAsync(objectPath, http.RequestAborted);
            if (length is null or <= 0) return Results.NotFound();
            http.Response.ContentLength = length;
            return Results.Stream(output => reader.ReadAsync(objectPath,
                // Keep a streaming copy below the large-object pool bucket even for non-seekable sources.
                (source, ct) => source.CopyToAsync(output, 64 * 1024, ct), http.RequestAborted), "image/jpeg");
        }
        if (!await ossService.ObjectExistsAsync(objectPath).ConfigureAwait(false))
            return Results.NotFound();
        var stream = await ossService.DownloadAsync(objectPath).ConfigureAwait(false);
        return Results.Stream(stream, "image/jpeg", enableRangeProcessing: false);
    }

    // 1. POST /api/oss/stage-image — 暂存图片到 OSS（multipart/form-data）
    //    原 gRPC 接受 proto bytes；HTTP 改为接受 multipart/form-data 文件上传。
    private static async Task<IResult> StageImage(
        IFormFile file,
        IOssService ossService,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("OssHttpEndpoints");

        if (file == null || file.Length == 0)
            return StudentHttpResponse.BadRequest("Image data is required");

        var contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "image/jpeg" : file.ContentType;
        var partId = Guid.NewGuid().ToString("N");

        try
        {
            using var stream = file.OpenReadStream();
            var stagingPath = await ossService.UploadAsync(
                stream, "upload.jpg", contentType, OssBucket.Uploads, $"staging/{partId}").ConfigureAwait(false);

            logger.LogDebug("StageImage: saved to {Path}, size={Size}", stagingPath, file.Length);

            return StudentHttpResponse.Ok(new StageImageResponse
            {
                Success = true,
                StagingPath = stagingPath
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "StageImage: failed to upload staging image");
            return StudentHttpResponse.Internal($"暂存上传失败: {ex.Message}");
        }
    }

    // 2. POST /api/oss/presigned-url — 获取预签名 URL
    private static async Task<IResult> GetPresignedUrl(
        [FromBody] GetPresignedUrlRequest request,
        IOssService ossService,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("OssHttpEndpoints");

        if (string.IsNullOrWhiteSpace(request.ObjectPath))
            return StudentHttpResponse.BadRequest("object_path is required");
        if (Domain.Services.SharedOriginalKeys.IsReservedOrUnsafe(request.ObjectPath))
            return StudentHttpResponse.NotFound("Object not found.");

        var expirySeconds = request.ExpirySeconds > 0 ? request.ExpirySeconds : DefaultPresignedUrlExpirySeconds;
        var size = string.IsNullOrWhiteSpace(request.Size) ? FullSize : request.Size.ToLowerInvariant();

        try
        {
            var exists = await ossService.ObjectExistsAsync(request.ObjectPath).ConfigureAwait(false);
            if (!exists)
                return StudentHttpResponse.NotFound($"Object not found: {request.ObjectPath}");

            // 原图请求：直接返回
            if (size == FullSize)
            {
                var url = await ossService.GetPresignedUrlAsync(request.ObjectPath, expirySeconds).ConfigureAwait(false);
                return StudentHttpResponse.Ok(new PresignedUrlResponse
                {
                    Url = url,
                    ExpirySeconds = expirySeconds
                });
            }

            // 缩略图请求：使用 ThumbnailHelper
            var loggerForHelper = loggerFactory.CreateLogger("ThumbnailHelper");
            var (thumbnailUrl, expiry) = await ThumbnailHelper.GetOrGenerateThumbnailAsync(
                request.ObjectPath, size, ossService, expirySeconds, loggerForHelper).ConfigureAwait(false);

            return StudentHttpResponse.Ok(new PresignedUrlResponse
            {
                Url = thumbnailUrl,
                ExpirySeconds = expiry
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetPresignedUrl: failed for path {Path}", request.ObjectPath);
            return StudentHttpResponse.Internal($"Failed to generate presigned URL: {ex.Message}");
        }
    }
}
