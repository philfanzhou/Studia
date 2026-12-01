using System;
using System.Collections.Generic;
using System.Linq;
using Ruoyu.Study.Common.Constants;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Services;

namespace Ruoyu.Study.Student.Service.Dtos;

// ========== Student DTOs ==========

public class StudentDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Grade { get; set; }
    public List<string> IdentityAccountIds { get; set; } = new();
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public bool IsDefault { get; set; }
}

public class CreateStudentRequest
{
    public string Name { get; set; } = string.Empty;
    public int Grade { get; set; }
    public List<string> IdentityAccountIds { get; set; } = new();
}

public class UpdateStudentRequest
{
    public string Name { get; set; } = string.Empty;
    public int Grade { get; set; }
    public List<string>? IdentityAccountIds { get; set; }
}

public class PagedStudentResponse
{
    public List<StudentDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class AccountListResponse
{
    public List<string> AccountIds { get; set; } = new();
}

public class StudentListResponse
{
    public List<StudentDto> Students { get; set; } = new();
}

// ========== Open Subject DTOs ==========

public class OpenSubjectDto
{
    public string Id { get; set; } = string.Empty;
    public int Subject { get; set; }
    public string OpenStartDate { get; set; } = string.Empty;
    public string OpenEndDate { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public class OpenSubjectsResponse
{
    public List<OpenSubjectDto> Subjects { get; set; } = new();
}

public class SetOpenSubjectsRequest
{
    public List<SetOpenSubjectItem> Subjects { get; set; } = new();
}

public class SetOpenSubjectItem
{
    public int Subject { get; set; }
    public string OpenStartDate { get; set; } = string.Empty;
    public string? OpenEndDate { get; set; }
}

public class AvailableSubjectsResponse
{
    public List<SubjectOptionDto> Subjects { get; set; } = new();
}

public class SubjectOptionDto
{
    public int Value { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
}

// ========== Image Upload DTOs ==========

public class ImageEntryDto
{
    public string Path { get; set; } = string.Empty;
    public string Type { get; set; } = "mistake";
}

public class UploadRecordDto
{
    public string ContentRevision { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string StudentId { get; set; } = string.Empty;
    public int Status { get; set; }
    public List<ImageEntryDto> ImageEntries { get; set; } = new();
    public List<int> ImageRotations { get; set; } = new();
    public string Comments { get; set; } = string.Empty;
    public string ReturnReason { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
}

public class UploadRecordsPageResult
{
    public List<UploadRecordDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class RemoveImageFromRecordResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool RecordDeleted { get; set; }
    public int RemainingImageCount { get; set; }
}

public class CheckImagesExistRequest
{
    public List<string> ImageHashes { get; set; } = new();
}

public class ImageExistenceInfoDto
{
    public int ImageIndex { get; set; }
    public bool Exists { get; set; }
    public string UploadRecordId { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
}

public class CheckImagesExistResponse
{
    public List<ImageExistenceInfoDto> Items { get; set; } = new();
}

public class ResetUploadRecordStatusRequest
{
    public int TargetStatus { get; set; }
}

public class RemoveImagesFromRecordRequest
{
    public List<string> ImagePaths { get; set; } = new();
}

public class RemoveImagesFromRecordResponse
{
    public bool Success { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
    public bool RecordDeleted { get; set; }
    public int RemainingImageCount { get; set; }
}

public class RotateUploadImageRequest
{
    public int ImageIndex { get; set; }
    public int Rotation { get; set; }
}

// ========== OSS DTOs ==========

public class StageImageResponse
{
    public bool Success { get; set; }
    public string StagingPath { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
}

public class PromoteHomeworkImagesRequest
{
    public string StudentId { get; set; } = string.Empty;
    public string HomeworkId { get; set; } = string.Empty;
    public List<string> PartIds { get; set; } = new();
}

public class HomeworkImagesRequest
{
    public string StudentId { get; set; } = string.Empty;
    public string HomeworkId { get; set; } = string.Empty;
    public List<string> ImagePaths { get; set; } = new();
}

public class HomeworkImagesResponse
{
    public bool Success { get; set; }
    public List<string> ImagePaths { get; set; } = new();
}

public class GetPresignedUrlRequest
{
    public string ObjectPath { get; set; } = string.Empty;
    public int ExpirySeconds { get; set; }
    public string? Size { get; set; }
}

public class PresignedUrlResponse
{
    public string Url { get; set; } = string.Empty;
    public int ExpirySeconds { get; set; }
}

// ========== Mapper ==========

/// <summary>
/// Domain Model → HTTP DTO 映射器。
/// 保持与原 gRPC ServiceImpl 的 ToStudentDto / MapToUploadRecordDto 完全一致的输出格式。
/// </summary>
internal static class StudentDtoMapper
{
    private const string IsoDateFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    public static StudentDto ToStudentDto(StudentProfileModel model) => new()
    {
        Id = model.Id.ToString(),
        Name = model.Name,
        Grade = (int)model.Grade,
        IdentityAccountIds = new List<string>(model.UserIds),
        CreatedAt = (long)(model.CreatedAt - DateTimeOffset.UnixEpoch).TotalSeconds,
        UpdatedAt = (long)(model.UpdatedAt - DateTimeOffset.UnixEpoch).TotalSeconds,
        IsDefault = model.IsDefault
    };

    public static UploadRecordDto ToUploadRecordDto(ImageUploadRecordModel record) => new()
    {
        ContentRevision = record.ContentRevision.ToString(),
        Id = record.Id.ToString(),
        StudentId = record.StudentId,
        Status = record.Status,
        ImageEntries = record.ImagePaths.Select(entry => new ImageEntryDto
        {
            Path = entry.Path,
            Type = entry.Type
        }).ToList(),
        ImageRotations = new List<int>(record.ImageRotations),
        Comments = record.Comments ?? string.Empty,
        ReturnReason = record.ReturnReason ?? string.Empty,
        CreatedAt = FormatTimestamp(record.CreatedAt),
        UpdatedAt = record.UpdatedAt.HasValue ? FormatTimestamp(record.UpdatedAt.Value) : string.Empty
    };

    public static OpenSubjectDto ToOpenSubjectDto(StudentOpenSubjectModel model, DateOnly currentDate) => new()
    {
        Id = model.Id.ToString(),
        Subject = model.Subject,
        OpenStartDate = model.OpenStartDate.ToString(SubjectConstants.DateFormat),
        OpenEndDate = model.OpenEndDate?.ToString(SubjectConstants.DateFormat) ?? string.Empty,
        IsActive = model.IsActiveOn(currentDate)
    };

    private static string FormatTimestamp(DateTimeOffset value)
    {
        return value == DateTimeOffset.MinValue ? string.Empty : value.UtcDateTime.ToString(IsoDateFormat);
    }
}
