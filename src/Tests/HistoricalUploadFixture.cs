using System.Text.Json;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Domain.Models;

namespace Ruoyu.Study.Student.Domain.Tests;

internal static class HistoricalUploadFixture
{
    internal static async Task SeedUploadAsync(this StudentDbContext context, ImageUploadRecordModel model)
    {
        var entity = new ImageUploadRecordEntity
        {
            Id = model.Id,
            StudentId = model.StudentId,
            Status = model.Status,
            ImagePaths = JsonSerializer.Serialize(model.ImagePaths, JsonSerializerOptions.Web),
            ImageRotations = JsonSerializer.Serialize(model.ImageRotations, JsonSerializerOptions.Web),
            Comments = model.Comments,
            ReturnReason = model.ReturnReason,
            CreatedAt = model.CreatedAt,
            UpdatedAt = model.UpdatedAt,
            PendingModel = model,
            Version = 0
        };
        await context.ImageUploadRecords.AddAsync(entity).ConfigureAwait(false);
    }
}
