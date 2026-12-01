using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Service.Dtos;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// Student CRUD + User Account + Open Subjects HTTP 端点（13 个，由 gRPC 13 RPC 1:1 迁移）。
/// 业务逻辑委托给 StudentProfileDomainService / StudentUserMappingDomainService / StudentOpenSubjectDomainService，
/// 与 StudentLearningServiceImpl 完全一致，仅做协议适配（proto → JSON）。
/// </summary>
public static partial class StudentHttpEndpoints
{
    public static IEndpointRouteBuilder MapStudentHttpEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api");

        // ===== Student CRUD (5) =====
        group.MapPost("/students", CreateStudent);
        group.MapGet("/students/{id:guid}", GetStudent);
        group.MapPut("/students/{id:guid}", UpdateStudent);
        group.MapDelete("/students/{id:guid}", DeleteStudent);
        group.MapGet("/students", ListStudents);

        // ===== User Account Management (5) =====
        group.MapGet("/students/{id:guid}/accounts", GetIdentityAccountsByStudentId);
        group.MapPost("/students/{id:guid}/accounts/{accountId}", LinkIdentityAccountToStudent);
        group.MapDelete("/students/{id:guid}/accounts/{accountId}", UnlinkIdentityAccountFromStudent);
        group.MapGet("/accounts/{accountId}/students", GetStudentsByIdentityAccountId);
        group.MapPut("/students/{id:guid}/default-account/{accountId}", SetDefaultStudent);

        // ===== Open Subjects (3) =====
        group.MapGet("/students/{id:guid}/subjects", GetStudentOpenSubjects);
        group.MapPut("/students/{id:guid}/subjects", SetStudentOpenSubjects);
        group.MapGet("/subjects/available", GetAvailableSubjects);

        return app;
    }

    // ===== Student CRUD =====

    // 1. POST /api/students — 创建学生
    private static async Task<IResult> CreateStudent(
        [FromBody] CreateStudentRequest request,
        StudentProfileDomainService profileService)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return StudentHttpResponse.BadRequest("Name is required");

        if (request.Name.Trim().Length > 100)
            return StudentHttpResponse.BadRequest("Name must not exceed 100 characters");

        if (request.Grade == (int)Grade.Unspecified)
            return StudentHttpResponse.BadRequest("Grade is required");

        if (request.IdentityAccountIds.Count == 0)
            return StudentHttpResponse.BadRequest("At least one Identity Account ID is required");

        var invalidIds = request.IdentityAccountIds.Where(id => !Guid.TryParse(id, out _)).ToList();
        if (invalidIds.Count > 0)
            return StudentHttpResponse.BadRequest($"Invalid Identity Account IDs: {string.Join(", ", invalidIds)}");

        var model = await profileService.CreateAsync(
            request.Name.Trim(),
            (Grade)request.Grade,
            request.IdentityAccountIds.ToList()).ConfigureAwait(false);

        return StudentHttpResponse.Ok(StudentDtoMapper.ToStudentDto(model));
    }

    // 2. GET /api/students/{id} — 查询学生详情
    private static async Task<IResult> GetStudent(
        Guid id,
        StudentProfileDomainService profileService)
    {
        var model = await profileService.GetByIdAsync(id).ConfigureAwait(false);
        if (model == null)
            return StudentHttpResponse.NotFound("Student not found");

        return StudentHttpResponse.Ok(StudentDtoMapper.ToStudentDto(model));
    }

    // 3. PUT /api/students/{id} — 更新学生
    private static async Task<IResult> UpdateStudent(
        Guid id,
        [FromBody] UpdateStudentRequest request,
        StudentProfileDomainService profileService)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return StudentHttpResponse.BadRequest("Name is required");

        if (request.Name.Trim().Length > 100)
            return StudentHttpResponse.BadRequest("Name must not exceed 100 characters");

        if (request.Grade == 0)
            return StudentHttpResponse.BadRequest("Grade is required");

        List<string>? userIds = null;
        if (request.IdentityAccountIds != null && request.IdentityAccountIds.Count > 0)
        {
            var invalidIds = request.IdentityAccountIds.Where(accId => !Guid.TryParse(accId, out _)).ToList();
            if (invalidIds.Count > 0)
                return StudentHttpResponse.BadRequest($"Invalid Identity Account IDs: {string.Join(", ", invalidIds)}");
            userIds = request.IdentityAccountIds.ToList();
        }

        var result = await profileService.UpdateAsync(
            id, request.Name.Trim(), (Grade)request.Grade, userIds).ConfigureAwait(false);

        if (!result)
            return StudentHttpResponse.NotFound("Student not found");

        return StudentHttpResponse.Ok();
    }

    // 4. DELETE /api/students/{id} — 删除学生
    private static async Task<IResult> DeleteStudent(
        Guid id,
        StudentProfileDomainService profileService)
    {
        var result = await profileService.DeleteAsync(id).ConfigureAwait(false);
        if (!result)
            return StudentHttpResponse.NotFound("Student not found");

        return StudentHttpResponse.Ok();
    }

    // 5. GET /api/students — 列表查询
    private static async Task<IResult> ListStudents(
        [FromQuery] string? name,
        [FromQuery] int? grade,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        StudentProfileDomainService profileService)
    {
        var normalizedPage = Math.Max(page ?? 1, 1);
        var normalizedPageSize = Math.Clamp(pageSize is > 0 ? pageSize.Value : 20, 1, 100);

        var nameFilter = string.IsNullOrWhiteSpace(name) ? null : name;
        Grade? gradeFilter = grade.HasValue && grade.Value != (int)Grade.Unspecified
            ? (Grade)grade.Value
            : null;

        var (items, totalCount) = await profileService.ListAsync(
            nameFilter, gradeFilter, normalizedPage, normalizedPageSize).ConfigureAwait(false);

        var response = new PagedStudentResponse
        {
            Items = items.Select(StudentDtoMapper.ToStudentDto).ToList(),
            TotalCount = totalCount,
            Page = normalizedPage,
            PageSize = normalizedPageSize
        };

        return StudentHttpResponse.Ok(response);
    }

    // ===== User Account Management =====

    // 6. GET /api/students/{id}/accounts — 查询学生的 Identity 账号列表
    private static async Task<IResult> GetIdentityAccountsByStudentId(
        Guid id,
        StudentUserMappingDomainService mappingService)
    {
        var accountIds = await mappingService.GetUserIdsByStudentIdAsync(id).ConfigureAwait(false);
        return StudentHttpResponse.Ok(new AccountListResponse { AccountIds = accountIds });
    }

    // 7. POST /api/students/{id}/accounts/{accountId} — 关联 Identity 账号到学生
    private static async Task<IResult> LinkIdentityAccountToStudent(
        Guid id,
        string accountId,
        StudentUserMappingDomainService mappingService)
    {
        if (string.IsNullOrWhiteSpace(accountId) || !Guid.TryParse(accountId, out _))
            return StudentHttpResponse.BadRequest("Invalid identity_account_id format");

        var result = await mappingService.LinkUserAsync(id, accountId).ConfigureAwait(false);
        if (!result)
            return StudentHttpResponse.NotFound("Student not found or account already linked");

        return StudentHttpResponse.Ok();
    }

    // 8. DELETE /api/students/{id}/accounts/{accountId} — 解除 Identity 账号关联
    private static async Task<IResult> UnlinkIdentityAccountFromStudent(
        Guid id,
        string accountId,
        StudentUserMappingDomainService mappingService)
    {
        if (string.IsNullOrWhiteSpace(accountId) || !Guid.TryParse(accountId, out _))
            return StudentHttpResponse.BadRequest("Invalid account_id format");

        var result = await mappingService.UnlinkUserAsync(id, accountId).ConfigureAwait(false);
        if (!result)
            return StudentHttpResponse.BadRequest("Student/mapping not found, or student must have at least one linked account");

        return StudentHttpResponse.Ok();
    }

    // 9. GET /api/accounts/{accountId}/students — 根据 Identity 账号查询学生列表
    private static async Task<IResult> GetStudentsByIdentityAccountId(
        string accountId,
        StudentUserMappingDomainService mappingService)
    {
        if (string.IsNullOrWhiteSpace(accountId) || !Guid.TryParse(accountId, out _))
            return StudentHttpResponse.BadRequest("Invalid account_id format");

        var profiles = await mappingService.GetStudentsByUserIdAsync(accountId).ConfigureAwait(false);
        var response = new StudentListResponse
        {
            Students = profiles.Select(StudentDtoMapper.ToStudentDto).ToList()
        };

        return StudentHttpResponse.Ok(response);
    }

    // 10. PUT /api/students/{id}/default-account/{accountId} — 设置默认学生
    private static async Task<IResult> SetDefaultStudent(
        Guid id,
        string accountId,
        StudentUserMappingDomainService mappingService)
    {
        if (string.IsNullOrWhiteSpace(accountId) || !Guid.TryParse(accountId, out _))
            return StudentHttpResponse.BadRequest("Invalid identity_account_id format");

        var result = await mappingService.SetDefaultStudentAsync(id, accountId).ConfigureAwait(false);
        if (!result)
            return StudentHttpResponse.NotFound("Student-user mapping not found");

        return StudentHttpResponse.Ok();
    }

    // ===== Open Subjects Management =====

    // 11. GET /api/students/{id}/subjects — 查询学生开放学科
    private static async Task<IResult> GetStudentOpenSubjects(
        Guid id,
        [FromQuery] bool activeOnly,
        StudentOpenSubjectDomainService openSubjectService)
    {
        List<StudentOpenSubjectModel> subjects;
        if (activeOnly)
        {
            subjects = await openSubjectService.GetActiveSubjectsAsync(id).ConfigureAwait(false);
        }
        else
        {
            subjects = await openSubjectService.GetAllSubjectsAsync(id).ConfigureAwait(false);
        }

        var currentDate = DateOnly.FromDateTime(DateTimeOffset.UtcNow.UtcDateTime);
        var response = new OpenSubjectsResponse
        {
            Subjects = subjects.Select(s => StudentDtoMapper.ToOpenSubjectDto(s, currentDate)).ToList()
        };

        return StudentHttpResponse.Ok(response);
    }

    // 12. PUT /api/students/{id}/subjects — 设置学生开放学科
    private static async Task<IResult> SetStudentOpenSubjects(
        Guid id,
        [FromBody] SetOpenSubjectsRequest request,
        StudentOpenSubjectDomainService openSubjectService,
        IUnitOfWork unitOfWork)
    {
        if (request.Subjects.Count == 0)
        {
            await openSubjectService.ClearStudentSubjectsAsync(id).ConfigureAwait(false);
            await unitOfWork.SaveChangesAsync().ConfigureAwait(false);
            return StudentHttpResponse.Ok();
        }

        var parsedSubjects = new List<(int subject, DateOnly startDate, DateOnly? endDate)>();
        foreach (var item in request.Subjects)
        {
            if (item.Subject < 1 || item.Subject > 9)
                return StudentHttpResponse.BadRequest($"Invalid subject value: {item.Subject}");

            if (!DateOnly.TryParse(item.OpenStartDate, out var startDate))
                return StudentHttpResponse.BadRequest($"Invalid start date: {item.OpenStartDate}");

            DateOnly? endDate = null;
            if (!string.IsNullOrEmpty(item.OpenEndDate))
            {
                if (!DateOnly.TryParse(item.OpenEndDate, out var parsed))
                    return StudentHttpResponse.BadRequest($"Invalid end date: {item.OpenEndDate}");
                endDate = parsed;
            }

            if (endDate.HasValue && endDate < startDate)
                return StudentHttpResponse.BadRequest("End date cannot be before start date");

            parsedSubjects.Add((item.Subject, startDate, endDate));
        }

        await openSubjectService.SetStudentSubjectsAsync(id, parsedSubjects).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync().ConfigureAwait(false);

        return StudentHttpResponse.Ok();
    }

    // 13. GET /api/subjects/available — 查询可用学科列表
    private static IResult GetAvailableSubjects()
    {
        var subjects = new AvailableSubjectsResponse
        {
            Subjects =
            {
                new SubjectOptionDto { Value = 1, Name = "CHINESE", DisplayName = "语文" },
                new SubjectOptionDto { Value = 2, Name = "MATHEMATICS", DisplayName = "数学" },
                new SubjectOptionDto { Value = 3, Name = "ENGLISH", DisplayName = "英语" },
                new SubjectOptionDto { Value = 4, Name = "PHYSICS", DisplayName = "物理" },
                new SubjectOptionDto { Value = 5, Name = "CHEMISTRY", DisplayName = "化学" },
                new SubjectOptionDto { Value = 6, Name = "BIOLOGY", DisplayName = "生物" },
                new SubjectOptionDto { Value = 7, Name = "HISTORY", DisplayName = "历史" },
                new SubjectOptionDto { Value = 8, Name = "GEOGRAPHY", DisplayName = "地理" },
                new SubjectOptionDto { Value = 9, Name = "POLITICS", DisplayName = "政治" }
            }
        };

        return StudentHttpResponse.Ok(subjects);
    }
}
