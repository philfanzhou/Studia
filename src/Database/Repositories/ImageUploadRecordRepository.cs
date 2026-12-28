using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Common.Database;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database.Repositories;

public class ImageUploadRecordRepository : IImageUploadRecordRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly StudentDbContext _dbContext;

    public ImageUploadRecordRepository(StudentDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<ImageUploadRecordModel?> GetByIdAsync(Guid id)
    {
        var entity = await _dbContext.Set<ImageUploadRecordEntity>().FindAsync(id).ConfigureAwait(false);
        return entity == null ? null : ToModel(entity);
    }

    public async Task<ImageUploadRecordModel?> GetByIdAndStudentIdAsync(Guid id, string studentId)
    {
        var entity = await _dbContext.Set<ImageUploadRecordEntity>()
            .FirstOrDefaultAsync(e => e.Id == id && e.StudentId == studentId)
            .ConfigureAwait(false);
        return entity == null ? null : ToModel(entity);
    }

    public Task<(List<ImageUploadRecordModel> Items, int TotalCount)> GetListAsync(
        string studentId, int status, int page, int pageSize)
    {
        var query = _dbContext.Set<ImageUploadRecordEntity>().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(studentId))
            query = query.Where(e => e.StudentId == studentId);

        if (status > 0)
            query = query.Where(e => e.Status == status);

        return ReadPageAsync(query.OrderByDescending(e => e.CreatedAt), page, pageSize);
    }

    public Task<(List<ImageUploadRecordModel> Items, int TotalCount)> GetPageForExistingStudentsAsync(
        int status, int page, int pageSize)
    {
        var uploads = _dbContext.Set<ImageUploadRecordEntity>().AsNoTracking();
        if (status > 0) uploads = uploads.Where(upload => upload.Status == status);

        var ordered = from upload in uploads
                      join student in _dbContext.StudentProfiles on upload.StudentId equals student.Id.ToString()
                      orderby upload.CreatedAt descending, student.CreatedAt descending, upload.Id
                      select upload;
        return ReadPageAsync(ordered, page, pageSize);
    }

    private static async Task<(List<ImageUploadRecordModel> Items, int TotalCount)> ReadPageAsync(
        IQueryable<ImageUploadRecordEntity> ordered, int page, int pageSize)
    {
        var totalCount = await ordered.CountAsync().ConfigureAwait(false);
        var entities = await ordered.Skip(PageOffset.FromPage(page, pageSize)).Take(pageSize)
            .ToListAsync().ConfigureAwait(false);
        return (entities.Select(ToModel).ToList(), totalCount);
    }

    public async Task<List<ImageUploadRecordModel>> GetExpiredRecordsAsync(int status, DateTimeOffset cutoff, int limit)
    {
        return await ReadByStatusAsync(_dbContext.Set<ImageUploadRecordEntity>()
            .Where(e => e.Status == status && e.CreatedAt < cutoff), limit).ConfigureAwait(false);
    }

    public async Task<List<ImageUploadRecordModel>> GetByStatusAsync(int status, int limit)
    {
        return await ReadByStatusAsync(_dbContext.Set<ImageUploadRecordEntity>()
            .Where(e => e.Status == status), limit).ConfigureAwait(false);
    }

    // One read path for the status-scoped batches: same ordering, same limit and same mapping.
    private async Task<List<ImageUploadRecordModel>> ReadByStatusAsync(IQueryable<ImageUploadRecordEntity> query, int limit)
    {
        var entities = await query
            .OrderBy(e => e.CreatedAt)
            .Take(limit)
            .ToListAsync().ConfigureAwait(false);

        return entities.Select(ToModel).ToList();
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var entity = await _dbContext.Set<ImageUploadRecordEntity>().FindAsync(id).ConfigureAwait(false);
        if (entity == null) return false;

        _dbContext.Set<ImageUploadRecordEntity>().Remove(entity);
        return true;
    }

    public async Task UpdateAsync(ImageUploadRecordModel model)
    {
        var entity = await _dbContext.Set<ImageUploadRecordEntity>().FindAsync(model.Id).ConfigureAwait(false);
        if (entity == null) return;

        entity.PendingModel = model;
        entity.Status = model.Status;
        entity.ImagePaths = JsonSerializer.Serialize(model.ImagePaths, JsonOptions);
        entity.ImageRotations = JsonSerializer.Serialize(model.ImageRotations, JsonOptions);
        entity.Comments = model.Comments;
        entity.ReturnReason = model.ReturnReason;
        entity.UpdatedAt = model.UpdatedAt;
        entity.Version = model.Version + 1;

        _dbContext.Entry(entity).Property(e => e.Version).OriginalValue = model.Version;
    }

    internal static ImageUploadRecordModel ToModel(ImageUploadRecordEntity entity)
    {
        return new ImageUploadRecordModel
        {
            Id = entity.Id,
            StudentId = entity.StudentId,
            Status = entity.Status,
            ImagePaths = ParseImagePaths(entity.ImagePaths),
            ImageRotations = ParseImageRotations(entity.ImageRotations),
            Comments = entity.Comments,
            ReturnReason = entity.ReturnReason,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
            ContentRevision = entity.ContentRevision,
            Version = entity.Version
        };
    }

    private static List<ImagePathEntry> ParseImagePaths(string? rawImagePaths)
    {
        if (string.IsNullOrWhiteSpace(rawImagePaths))
        {
            return new();
        }

        try
        {
            using var document = JsonDocument.Parse(rawImagePaths);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                var result = new List<ImagePathEntry>();
                foreach (var item in document.RootElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        // New format: {"path":"...","type":"..."}
                        var path = item.TryGetProperty("path", out var pathProp) && pathProp.ValueKind == JsonValueKind.String
                            ? pathProp.GetString()
                            : null;
                        var type = item.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String
                            ? typeProp.GetString()
                            : "mistake";
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            result.Add(new ImagePathEntry { Path = path, Type = type ?? "mistake" });
                        }
                    }
                    else if (item.ValueKind == JsonValueKind.String)
                    {
                        // Backward compatibility: plain string array ["path1", "path2"]
                        var path = item.GetString();
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            result.Add(new ImagePathEntry { Path = path, Type = "mistake" });
                        }
                    }
                }
                return result;
            }

            if (document.RootElement.ValueKind == JsonValueKind.String)
            {
                var singlePath = document.RootElement.GetString();
                return string.IsNullOrWhiteSpace(singlePath)
                    ? new()
                    : new List<ImagePathEntry> { new() { Path = singlePath, Type = "mistake" } };
            }
        }
        catch (JsonException)
        {
            // Backward compatibility: treat non-JSON content as a single path string.
        }

        return new List<ImagePathEntry> { new() { Path = rawImagePaths, Type = "mistake" } };
    }

    private static List<int> ParseImageRotations(string? rawImageRotations)
    {
        if (string.IsNullOrWhiteSpace(rawImageRotations))
        {
            return new();
        }

        try
        {
            using var document = JsonDocument.Parse(rawImageRotations);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                return document.RootElement.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.Number)
                    .Select(item => item.GetInt32())
                    .ToList();
            }
        }
        catch (JsonException)
        {
            // 忽略解析错误，返回空列表
        }

        return new();
    }
}
