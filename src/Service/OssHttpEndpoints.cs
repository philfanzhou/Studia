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

public static class OssHttpEndpoints
{
    private const int DefaultPresignedUrlExpirySeconds = 3600;
    private const string FullSize = "full";

    public static IEndpointRouteBuilder MapOssHttpEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/oss/presigned-url", GetPresignedUrl);
        return app;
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

    private static async Task<IResult> GetPresignedUrl(
        [FromBody] GetPresignedUrlRequest request,
        IOssService ossService,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("OssHttpEndpoints");

        if (string.IsNullOrWhiteSpace(request.ObjectPath))
            return StudentHttpResponse.BadRequest("object_path is required");
        if (!Domain.Services.SharedOriginalKeys.IsStudentImage(request.ObjectPath))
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
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }
}
