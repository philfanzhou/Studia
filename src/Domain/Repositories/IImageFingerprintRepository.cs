using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Repositories;

public interface IImageFingerprintRepository
{
    Task AddRangeAsync(List<ImageFingerprintModel> models);
    Task<List<ImageFingerprintModel>> GetByHashesAndStudentIdAsync(List<string> hashes, string studentId);
    Task RemoveByUploadRecordIdAsync(Guid uploadRecordId);
    Task RemoveByOssPathAsync(string ossPath);
    Task RemoveByUploadRecordAndOssPathAsync(Guid uploadRecordId, string ossPath);
    Task<bool> ExistsByOssPathAsync(string ossPath);
    Task<List<string>> GetAllOssPathsAsync();
    Task<List<ImageFingerprintModel>> GetOrphanedAsync(int batchSize, Guid? afterId = null);
    Task UpdateOssPathAsync(string oldPath, string newPath);
    Task<List<ImageFingerprintModel>> GetSyntheticHashRowsAsync(int batchSize, Guid? afterId = null);
    Task UpdateHashAsync(Guid id, string hash);
    Task RemoveByIdAsync(Guid id);
}
