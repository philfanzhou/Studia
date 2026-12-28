using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Service.Dtos;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// Student upload record operations and the global upload list.
/// </summary>
public static partial class ImageUploadHttpEndpoints
{
    public static IEndpointRouteBuilder MapImageUploadHttpEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api");

        group.MapGet("/students/{studentId}/uploads/{recordId:guid}/pages/{position:int}", ReadUploadPageAsync);
        group.MapGet("/students/{studentId}/uploads/{recordId:guid}", GetUploadRecord);
        group.MapGet("/students/{studentId}/uploads", GetUploadRecords);
        group.MapDelete("/students/{studentId}/uploads/{recordId:guid}", DeleteUploadRecord);
        group.MapDelete("/students/{studentId}/uploads/{recordId:guid}/images/{index:int}", RemoveImageFromRecord);
        group.MapPost("/students/{studentId}/uploads/check-images", CheckImagesExist);
        group.MapPost("/students/{studentId}/uploads/{recordId:guid}/reset-status", ResetUploadRecordStatus);
        group.MapPost("/students/{studentId}/uploads/{recordId:guid}/remove-images", RemoveImagesFromRecord);
        group.MapDelete("/students/{studentId}/uploads/{recordId:guid}/after-review", DeleteUploadRecordAfterReview);
        group.MapPost("/students/{studentId}/uploads/{recordId:guid}/rotate", RotateUploadImage);

        // ===== Global upload query =====
        group.MapGet("/uploads", GetAllUploadRecords);

        return app;
    }

    // Only the current learner-scoped record selects the object. Never accept a key or follow a URL.
    internal static async Task<IResult> ReadUploadPageAsync(string studentId, Guid recordId, int position,
        ImageUploadDomainService uploads, IOssService storage, HttpContext http)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (string.IsNullOrWhiteSpace(studentId) || recordId == Guid.Empty || position < 1)
            return Results.NotFound();
        var record = await uploads.GetUploadRecordAsync(recordId, studentId);
        if (record?.Id != recordId || record.StudentId != studentId || position > record.ImagePaths.Count)
            return Results.NotFound();
        var key = record.ImagePaths[position - 1]?.Path;
        if (key == null || SharedOriginalKeys.IsReservedOrUnsafe(key) ||
            !key.StartsWith($"uploads/{studentId}/", StringComparison.Ordinal) ||
            !(key.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
              key.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)))
            return Results.NotFound();
        return await OssHttpEndpoints.ReadJpegAsync(key, storage, http);
    }

    // 3. GET /api/students/{studentId}/uploads/{recordId} — 查询上传记录详情
    private static async Task<IResult> GetUploadRecord(
        string studentId,
        Guid recordId,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        var record = await imageUploadService.GetUploadRecordAsync(recordId, studentId).ConfigureAwait(false);
        if (record == null)
            return StudentHttpResponse.NotFound("Upload record not found");

        return StudentHttpResponse.Ok(StudentDtoMapper.ToUploadRecordDto(record));
    }

    // 4. GET /api/students/{studentId}/uploads — 查询上传记录列表
    private static async Task<IResult> GetUploadRecords(
        string studentId,
        [FromQuery] int? status,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        var (items, totalCount) = await imageUploadService.GetUploadRecordsAsync(
            studentId,
            status ?? 0,
            page ?? 0,
            pageSize ?? 0).ConfigureAwait(false);

        var result = new UploadRecordsPageResult
        {
            Items = items.Select(StudentDtoMapper.ToUploadRecordDto).ToList(),
            TotalCount = totalCount,
            Page = page ?? 0,
            PageSize = pageSize ?? 0
        };

        return StudentHttpResponse.Ok(result);
    }

    // 5. DELETE /api/students/{studentId}/uploads/{recordId} — 删除上传记录
    private static async Task<IResult> DeleteUploadRecord(
        string studentId,
        Guid recordId,
        [FromQuery] bool? deleteOssFiles,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        var success = await imageUploadService.DeleteUploadRecordAsync(
            recordId, studentId, deleteOssFiles ?? true).ConfigureAwait(false);

        if (!success)
            return StudentHttpResponse.BadRequest("Upload record not found or currently processing");

        return StudentHttpResponse.Ok();
    }

    // 6. DELETE /api/students/{studentId}/uploads/{recordId}/images/{index} — 删除记录中的单张图片
    private static async Task<IResult> RemoveImageFromRecord(
        string studentId,
        Guid recordId,
        int index,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        if (index < 0)
            return StudentHttpResponse.BadRequest("Image index must be non-negative");

        var result = await imageUploadService.RemoveImageFromRecordAsync(
            recordId, studentId, index).ConfigureAwait(false);

        var response = new RemoveImageFromRecordResponse
        {
            Success = result.Success,
            Message = result.Message ?? string.Empty,
            RecordDeleted = result.RecordDeleted,
            RemainingImageCount = result.RemainingImageCount
        };

        return StudentHttpResponse.Ok(response);
    }

    // 7. POST /api/students/{studentId}/uploads/check-images — 检查图片是否已存在
    private static async Task<IResult> CheckImagesExist(
        string studentId,
        [FromBody] CheckImagesExistRequest request,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        if (request.ImageHashes.Count == 0)
            return StudentHttpResponse.BadRequest("At least one image hash is required");

        var results = await imageUploadService.CheckImagesExistAsync(
            studentId, request.ImageHashes.ToList()).ConfigureAwait(false);

        var response = new CheckImagesExistResponse
        {
            Items = results.Select(r => new ImageExistenceInfoDto
            {
                ImageIndex = r.ImageIndex,
                Exists = r.Exists,
                UploadRecordId = r.UploadRecordId.ToString(),
                CreatedAt = r.CreatedAt == DateTimeOffset.MinValue
                    ? string.Empty
                    : r.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
            }).ToList()
        };

        return StudentHttpResponse.Ok(response);
    }

    // 9. POST /api/students/{studentId}/uploads/{recordId}/reset-status — 重置上传记录状态
    private static async Task<IResult> ResetUploadRecordStatus(
        string studentId,
        Guid recordId,
        [FromBody] ResetUploadRecordStatusRequest request,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        var targetStatus = (Domain.Services.UploadStatus)request.TargetStatus;
        var success = await imageUploadService.ResetUploadRecordStatusAsync(
            recordId, studentId, targetStatus).ConfigureAwait(false);

        if (!success)
            return StudentHttpResponse.NotFound("Upload record not found");

        return StudentHttpResponse.Ok();
    }

    // 10. POST /api/students/{studentId}/uploads/{recordId}/remove-images — 批量删除记录中的图片
    private static async Task<IResult> RemoveImagesFromRecord(
        string studentId,
        Guid recordId,
        [FromBody] RemoveImagesFromRecordRequest request,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        var result = await imageUploadService.RemoveImagesFromRecordAsync(
            recordId, studentId, request.ImagePaths.ToList()).ConfigureAwait(false);

        var response = new RemoveImagesFromRecordResponse
        {
            Success = result.Success,
            ErrorMessage = result.ErrorMessage ?? string.Empty,
            RecordDeleted = result.RecordDeleted,
            RemainingImageCount = result.RemainingImageCount
        };

        return StudentHttpResponse.Ok(response);
    }

    // 12. DELETE /api/students/{studentId}/uploads/{recordId}/after-review — 审核后删除上传记录
    private static async Task<IResult> DeleteUploadRecordAfterReview(
        string studentId,
        Guid recordId,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        var success = await imageUploadService.DeleteUploadRecordAfterReviewAsync(
            recordId, studentId).ConfigureAwait(false);

        if (!success)
            return StudentHttpResponse.NotFound("Upload record not found");

        return StudentHttpResponse.Ok();
    }

    // 14. POST /api/students/{studentId}/uploads/{recordId}/rotate — 旋转上传图片
    private static async Task<IResult> RotateUploadImage(
        string studentId,
        Guid recordId,
        [FromBody] RotateUploadImageRequest request,
        ImageUploadDomainService imageUploadService)
    {
        if (MissingStudentIdError(studentId) is { } studentIdError)
            return studentIdError;

        var success = await imageUploadService.RotateUploadImageAsync(
            recordId, studentId, request.ImageIndex, request.Rotation).ConfigureAwait(false);

        if (!success)
            return StudentHttpResponse.BadRequest("Failed to rotate image");

        return StudentHttpResponse.Ok();
    }

    // 15. GET /api/uploads — 全局上传记录分页查询（支持无 studentId）
    private static async Task<IResult> GetAllUploadRecords(
        [FromQuery] string? studentId,
        [FromQuery] int? status,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        IImageUploadRecordRepository uploadRecordRepository)
    {
        var normalizedPage = PageQuery.NormalizePage(page);
        var normalizedPageSize = PageQuery.NormalizePageSize(pageSize);

        var studentIdFilter = string.IsNullOrWhiteSpace(studentId) ? null : studentId;
        var statusFilter = (status.HasValue && status.Value != 0) ? status.Value : -1;

        var (items, totalCount) = studentIdFilter is null
            ? await uploadRecordRepository.GetPageForExistingStudentsAsync(statusFilter, normalizedPage, normalizedPageSize).ConfigureAwait(false)
            : await uploadRecordRepository.GetListAsync(studentIdFilter, statusFilter, normalizedPage, normalizedPageSize).ConfigureAwait(false);

        var result = new UploadRecordsPageResult
        {
            Items = items.Select(StudentDtoMapper.ToUploadRecordDto).ToList(),
            TotalCount = totalCount,
            Page = normalizedPage,
            PageSize = normalizedPageSize
        };

        return StudentHttpResponse.Ok(result);
    }

    private static IResult? MissingStudentIdError(string studentId) =>
        string.IsNullOrWhiteSpace(studentId) ? StudentHttpResponse.BadRequest("StudentId is required") : null;
}
