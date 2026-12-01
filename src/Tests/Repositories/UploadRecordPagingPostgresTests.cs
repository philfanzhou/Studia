using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Database.Repositories;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public class UploadRecordPagingPostgresTests
{
    [Fact]
    public async Task GlobalPagesIncludeOlderUploadsAndOnlyMatchingProfilesAndStatus()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        await using var db = fixture.Context();
        var first = DateTimeOffset.UnixEpoch;
        var profile = new StudentProfileEntity { Name = "Student", CreatedAt = first };
        db.StudentProfiles.Add(profile);
        db.AddRange(Enumerable.Range(1, 1000).Select(index =>
            new StudentProfileEntity { Name = "Newer student", CreatedAt = first.AddMinutes(index) }));
        var records = Enumerable.Range(0, 1001).Select(index => new ImageUploadRecordEntity
        {
            StudentId = profile.Id.ToString(), Status = 2, CreatedAt = first.AddMinutes(index)
        }).ToList();
        db.AddRange(records);
        db.Add(new ImageUploadRecordEntity { StudentId = Guid.NewGuid().ToString(), Status = 2 });
        db.Add(new ImageUploadRecordEntity { StudentId = profile.Id.ToString(), Status = 3 });
        await db.SaveChangesAsync();

        var repository = new ImageUploadRecordRepository(db);
        var last = await repository.GetPageForExistingStudentsAsync(2, 11, 100);
        Assert.Equal(1001, last.TotalCount);
        Assert.Equal(records[0].Id, Assert.Single(last.Items).Id);

        var distant = await repository.GetPageForExistingStudentsAsync(2, int.MaxValue, 100);
        Assert.Empty(distant.Items);
        Assert.Equal(1001, distant.TotalCount);
    }
}
