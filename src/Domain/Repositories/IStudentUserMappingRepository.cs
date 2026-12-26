using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Repositories;

public interface IStudentUserMappingRepository
{
    Task AddAsync(StudentUserMappingModel model);
    Task AddRangeAsync(List<StudentUserMappingModel> models);
    Task<bool> DeleteAsync(Guid studentId, string userId);
    Task<List<StudentUserMappingModel>> GetByStudentIdAsync(Guid studentId);
    Task<List<StudentProfileModel>> GetProfilesByUserIdAsync(string userId);
    Task<bool> ExistsAsync(Guid studentId, string userId);
    Task<int> CountByStudentIdAsync(Guid studentId);
    Task DeleteByStudentIdAsync(Guid studentId);
    Task SetDefaultAsync(Guid studentId, string userId);
    Task ClearDefaultByUserIdAsync(string userId);
}
