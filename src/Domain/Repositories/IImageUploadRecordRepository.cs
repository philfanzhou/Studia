using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Repositories;

public interface IImageUploadRecordRepository
{
    Task<ImageUploadRecordModel?> GetByIdAsync(Guid id);
    Task<ImageUploadRecordModel?> GetByIdAndStudentIdAsync(Guid id, string studentId);
    Task<(List<ImageUploadRecordModel> Items, int TotalCount)> GetListAsync(
        string studentId, int status, int page, int pageSize);
    Task<(List<ImageUploadRecordModel> Items, int TotalCount)> GetPageForExistingStudentsAsync(
        int status, int page, int pageSize);
    Task<bool> DeleteAsync(Guid id);
    Task UpdateAsync(ImageUploadRecordModel model);
    Task<List<ImageUploadRecordModel>> GetExpiredRecordsAsync(int status, DateTimeOffset cutoff, int limit);
    Task<List<ImageUploadRecordModel>> GetByStatusAsync(int status, int limit);
}
