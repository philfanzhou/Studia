using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Ruoyu.Study.Common.Constants;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Service.Dtos;

namespace Ruoyu.Study.Student.Service;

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

    private static async Task<IResult> CreateStudent(
        [FromBody] CreateStudentRequest request,
        StudentProfileDomainService profileService)
    {
        var nameError = ValidateStudentName(request.Name);
        if (nameError != null)
            return StudentHttpResponse.BadRequest(nameError);

        if (request.Grade == (int)Grade.Unspecified)
            return StudentHttpResponse.BadRequest("Grade is required");

        if (request.IdentityAccountIds.Count == 0)
            return StudentHttpResponse.BadRequest("At least one Identity Account ID is required");

        var invalidIdsError = FindInvalidIdentityAccountIds(request.IdentityAccountIds);
        if (invalidIdsError != null)
            return StudentHttpResponse.BadRequest(invalidIdsError);

        var model = await profileService.CreateAsync(
            request.Name.Trim(),
            (Grade)request.Grade,
            request.IdentityAccountIds.ToList()).ConfigureAwait(false);

        return StudentHttpResponse.Ok(StudentDtoMapper.ToStudentDto(model));
    }

    private static async Task<IResult> GetStudent(
        Guid id,
        StudentProfileDomainService profileService)
    {
        var model = await profileService.GetByIdAsync(id).ConfigureAwait(false);
        if (model == null)
            return StudentHttpResponse.NotFound("Student not found");

        return StudentHttpResponse.Ok(StudentDtoMapper.ToStudentDto(model));
    }

    private static async Task<IResult> UpdateStudent(
        Guid id,
        [FromBody] UpdateStudentRequest request,
        StudentProfileDomainService profileService)
    {
        var nameError = ValidateStudentName(request.Name);
        if (nameError != null)
            return StudentHttpResponse.BadRequest(nameError);

        if (request.Grade == 0)
            return StudentHttpResponse.BadRequest("Grade is required");

        List<string>? userIds = null;
        if (request.IdentityAccountIds != null && request.IdentityAccountIds.Count > 0)
        {
            var invalidIdsError = FindInvalidIdentityAccountIds(request.IdentityAccountIds);
            if (invalidIdsError != null)
                return StudentHttpResponse.BadRequest(invalidIdsError);
            userIds = request.IdentityAccountIds.ToList();
        }

        var result = await profileService.UpdateAsync(
            id, request.Name.Trim(), (Grade)request.Grade, userIds).ConfigureAwait(false);

        if (!result)
            return StudentHttpResponse.NotFound("Student not found");

        return StudentHttpResponse.Ok();
    }

    private static async Task<IResult> DeleteStudent(
        Guid id,
        StudentProfileDomainService profileService)
    {
        var result = await profileService.DeleteAsync(id).ConfigureAwait(false);
        if (!result)
            return StudentHttpResponse.NotFound("Student not found");

        return StudentHttpResponse.Ok();
    }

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

    private static async Task<IResult> GetIdentityAccountsByStudentId(
        Guid id,
        StudentUserMappingDomainService mappingService)
    {
        var accountIds = await mappingService.GetUserIdsByStudentIdAsync(id).ConfigureAwait(false);
        return StudentHttpResponse.Ok(new AccountListResponse { AccountIds = accountIds });
    }

    private static async Task<IResult> LinkIdentityAccountToStudent(
        Guid id,
        string accountId,
        StudentUserMappingDomainService mappingService)
    {
        if (!IsValidAccountId(accountId))
            return StudentHttpResponse.BadRequest("Invalid identity_account_id format");

        var result = await mappingService.LinkUserAsync(id, accountId).ConfigureAwait(false);
        if (!result)
            return StudentHttpResponse.NotFound("Student not found or account already linked");

        return StudentHttpResponse.Ok();
    }

    private static async Task<IResult> UnlinkIdentityAccountFromStudent(
        Guid id,
        string accountId,
        StudentUserMappingDomainService mappingService)
    {
        if (!IsValidAccountId(accountId))
            return StudentHttpResponse.BadRequest("Invalid account_id format");

        var result = await mappingService.UnlinkUserAsync(id, accountId).ConfigureAwait(false);
        if (!result)
            return StudentHttpResponse.BadRequest("Student/mapping not found, or student must have at least one linked account");

        return StudentHttpResponse.Ok();
    }

    private static async Task<IResult> GetStudentsByIdentityAccountId(
        string accountId,
        StudentUserMappingDomainService mappingService)
    {
        if (!IsValidAccountId(accountId))
            return StudentHttpResponse.BadRequest("Invalid account_id format");

        var profiles = await mappingService.GetStudentsByUserIdAsync(accountId).ConfigureAwait(false);
        var response = new StudentListResponse
        {
            Students = profiles.Select(StudentDtoMapper.ToStudentDto).ToList()
        };

        return StudentHttpResponse.Ok(response);
    }

    private static async Task<IResult> SetDefaultStudent(
        Guid id,
        string accountId,
        StudentUserMappingDomainService mappingService)
    {
        if (!IsValidAccountId(accountId))
            return StudentHttpResponse.BadRequest("Invalid identity_account_id format");

        var result = await mappingService.SetDefaultStudentAsync(id, accountId).ConfigureAwait(false);
        if (!result)
            return StudentHttpResponse.NotFound("Student-user mapping not found");

        return StudentHttpResponse.Ok();
    }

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
            if (!SubjectConstants.IsValid(item.Subject))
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

    private static IResult GetAvailableSubjects()
    {
        var subjects = new AvailableSubjectsResponse
        {
            Subjects = SubjectConstants.Available.Select(subject => new SubjectOptionDto
            {
                Value = subject.Value,
                Name = subject.Name,
                DisplayName = subject.DisplayName
            }).ToList()
        };

        return StudentHttpResponse.Ok(subjects);
    }

    /// <summary>Returns the request validation message for a student name, or null when the name is accepted.</summary>
    private static string? ValidateStudentName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Name is required";

        if (name.Trim().Length > 100)
            return "Name must not exceed 100 characters";

        return null;
    }

    /// <summary>Returns the request validation message for identity account IDs that are not UUIDs, or null when all are valid.</summary>
    private static string? FindInvalidIdentityAccountIds(IEnumerable<string> accountIds)
    {
        var invalidIds = accountIds.Where(id => !Guid.TryParse(id, out _)).ToList();
        return invalidIds.Count > 0
            ? $"Invalid Identity Account IDs: {string.Join(", ", invalidIds)}"
            : null;
    }

    /// <summary>Returns whether an identity account ID is a well-formed UUID.</summary>
    private static bool IsValidAccountId(string accountId) =>
        !string.IsNullOrWhiteSpace(accountId) && Guid.TryParse(accountId, out _);
}
