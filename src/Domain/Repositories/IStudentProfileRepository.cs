using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Repositories;

public interface IStudentProfileRepository
{
    Task AddAsync(StudentProfileModel model);
    Task<StudentProfileModel?> GetByIdAsync(Guid id);
    Task<bool> UpdateAsync(StudentProfileModel model);
    Task<bool> DeleteAsync(Guid id);
    Task<(List<StudentProfileModel> Items, int TotalCount)> ListAsync(string? nameFilter, Grade? gradeFilter, int page, int pageSize);
}
