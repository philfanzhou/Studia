using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Domain.Services;

public class StudentProfileDomainService
{
    private readonly IStudentProfileRepository _repository;
    private readonly IStudentUserMappingRepository _mappingRepository;
    private readonly IUnitOfWork _unitOfWork;

    public StudentProfileDomainService(
        IStudentProfileRepository repository,
        IStudentUserMappingRepository mappingRepository,
        IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _mappingRepository = mappingRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<StudentProfileModel> CreateAsync(string name, Grade grade, List<string> userIds)
    {
        var model = new StudentProfileModel
        {
            Id = Guid.NewGuid(),
            Name = name,
            Grade = grade,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            UserIds = userIds
        };

        await _repository.AddAsync(model).ConfigureAwait(false);

        await _mappingRepository.AddRangeAsync(BuildMappings(model.Id, userIds)).ConfigureAwait(false);
        await _unitOfWork.SaveChangesAsync().ConfigureAwait(false);
        return model;
    }

    public async Task<bool> UpdateAsync(Guid id, string name, Grade grade, List<string>? userIds = null)
    {
        var exist = await _repository.GetByIdAsync(id).ConfigureAwait(false);
        if (exist == null) return false;

        exist.Name = name;
        exist.Grade = grade;
        exist.UpdatedAt = DateTimeOffset.UtcNow;

        await _repository.UpdateAsync(exist).ConfigureAwait(false);

        if (userIds != null)
        {
            await _mappingRepository.DeleteByStudentIdAsync(id).ConfigureAwait(false);

            await _mappingRepository.AddRangeAsync(BuildMappings(id, userIds)).ConfigureAwait(false);
            exist.UserIds = userIds;
        }

        await _unitOfWork.SaveChangesAsync().ConfigureAwait(false);
        return true;
    }

    public async Task<StudentProfileModel?> GetByIdAsync(Guid id)
    {
        var profile = await _repository.GetByIdAsync(id).ConfigureAwait(false);
        if (profile == null) return null;

        profile.UserIds = await FindUserIdsAsync(id).ConfigureAwait(false);
        return profile;
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var exist = await _repository.GetByIdAsync(id).ConfigureAwait(false);
        if (exist == null) return false;

        await _mappingRepository.DeleteByStudentIdAsync(id).ConfigureAwait(false);
        await _repository.DeleteAsync(id).ConfigureAwait(false);
        await _unitOfWork.SaveChangesAsync().ConfigureAwait(false);
        return true;
    }

    public async Task<(List<StudentProfileModel> Items, int TotalCount)> ListAsync(string? nameFilter, Grade? gradeFilter, int page, int pageSize)
    {
        var (items, totalCount) = await _repository.ListAsync(nameFilter, gradeFilter, page, pageSize).ConfigureAwait(false);

        foreach (var item in items)
        {
            item.UserIds = await FindUserIdsAsync(item.Id).ConfigureAwait(false);
        }

        return (items, totalCount);
    }

    private static List<StudentUserMappingModel> BuildMappings(Guid studentId, IEnumerable<string> userIds) =>
        userIds.Select(uid => new StudentUserMappingModel
        {
            StudentId = studentId,
            UserId = uid
        }).ToList();

    private async Task<List<string>> FindUserIdsAsync(Guid studentId)
    {
        var mappings = await _mappingRepository.GetByStudentIdAsync(studentId).ConfigureAwait(false);
        return mappings.Select(m => m.UserId).ToList();
    }
}
