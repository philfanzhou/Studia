using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Student.Database.Entities;

namespace Ruoyu.Study.Student.Database;

public class StudentDbContext : DbContext
{
    internal DbContextOptions<StudentDbContext> ContextOptions { get; }

    public StudentDbContext(DbContextOptions<StudentDbContext> options) : base(options)
    {
        ContextOptions = options;
    }

    public DbSet<StudentProfileEntity> StudentProfiles { get; set; } = null!;
    public DbSet<StudentUserMappingEntity> StudentUserMappings { get; set; } = null!;
    public DbSet<StudentOpenSubjectEntity> StudentOpenSubjects { get; set; } = null!;
    public DbSet<ImageUploadRecordEntity> ImageUploadRecords { get; set; } = null!;
    public DbSet<TextbookListeningSessionEntity> TextbookListeningSessions => Set<TextbookListeningSessionEntity>();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        // Only a successful provider save exposes RETURNING values to callers.
        // Detached entries (including discarded failed writes) cannot leak into a later save.
        foreach (var entry in ChangeTracker.Entries<ImageUploadRecordEntity>())
        {
            var entity = entry.Entity;
            if (entity.PendingModel is not { } model) continue;
            model.ContentRevision = entity.ContentRevision;
            model.Version = entity.Version;
            entity.PendingModel = null;
        }
        return count;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<StudentProfileEntity>(entity =>
        {
            entity.HasIndex(e => e.Name);
        });

        modelBuilder.Entity<StudentUserMappingEntity>(entity =>
        {
            entity.HasKey(e => new { e.StudentId, e.UserId });
            entity.HasIndex(e => e.UserId);
            entity.HasOne(e => e.Student)
                  .WithMany()
                  .HasForeignKey(e => e.StudentId)
                  .OnDelete(DeleteBehavior.Cascade);
        });



        modelBuilder.Entity<StudentOpenSubjectEntity>(entity =>
        {
            entity.HasIndex(e => new { e.StudentId, e.Subject }).IsUnique();
            entity.HasIndex(e => new { e.StudentId, e.OpenStartDate, e.OpenEndDate });
            entity.HasOne(e => e.Student)
                  .WithMany()
                  .HasForeignKey(e => e.StudentId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ImageUploadRecordEntity>(entity =>
        {
            entity.HasIndex(e => e.StudentId);
            entity.HasIndex(e => new { e.StudentId, e.Status });
            entity.HasIndex(e => new { e.Status, e.CreatedAt });
            entity.Property(e => e.Version).IsConcurrencyToken();
            var revision = entity.Property(e => e.ContentRevision)
                .HasDefaultValueSql("gen_random_uuid()").ValueGeneratedOnAddOrUpdate();
            revision.Metadata.SetBeforeSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
            revision.Metadata.SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
        });

        modelBuilder.Entity<ImageFingerprintEntity>(entity =>
        {
            entity.HasIndex(e => new { e.Hash, e.StudentId });
            entity.HasIndex(e => e.UploadRecordId);
            entity.HasOne(e => e.UploadRecord)
                  .WithMany()
                  .HasForeignKey(e => e.UploadRecordId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<TextbookListeningSessionEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.StudentId, e.StartedAt });
            entity.HasIndex(e => e.VisitId);
            entity.HasOne(e => e.Student)
                  .WithMany()
                  .HasForeignKey(e => e.StudentId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
