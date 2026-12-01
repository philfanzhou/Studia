using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;

namespace Ruoyu.Study.Student.Host.Services.ImageUpload;

public class FingerprintCleanupOptions
{
    public int IntervalHours { get; set; } = 6;
    public int CompletedRetentionDays { get; set; } = 30;
    public int FailedRetentionDays { get; set; } = 7;
    public int ReturnedRetentionDays { get; set; } = 30;
    public int StalePendingRetentionDays { get; set; } = 7;
    public int BatchSize { get; set; } = 500;
}

public class FingerprintCleanupWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<FingerprintCleanupWorker> _logger;
    private readonly TimeSpan _interval;

    public FingerprintCleanupWorker(
        IServiceProvider serviceProvider,
        IOptions<FingerprintCleanupOptions> options,
        ILogger<FingerprintCleanupWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _interval = TimeSpan.FromHours(options.Value.IntervalHours);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Fingerprint cleanup background service started");

        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CleanupAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fingerprint cleanup task failed");
            }

            await Task.Delay(_interval, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task CleanupAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting fingerprint cleanup...");

        using var scope = _serviceProvider.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<FingerprintCleanupOptions>>().Value;
        var uploadRecordRepo = scope.ServiceProvider.GetRequiredService<IImageUploadRecordRepository>();
        var ossService = scope.ServiceProvider.GetRequiredService<IOssService>();
        var protection = scope.ServiceProvider.GetRequiredService<ISourceObjectProtection>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var now = DateTimeOffset.UtcNow;
        var totalDeleted = 0;

        totalDeleted += await CleanupByStatusAsync(
            uploadRecordRepo, ossService, protection, unitOfWork,
            (int)UploadStatus.Processing,
            now.AddDays(-options.CompletedRetentionDays),
            "Processing",
            options.BatchSize,
            cancellationToken).ConfigureAwait(false);

        totalDeleted += await CleanupByStatusAsync(
            uploadRecordRepo, ossService, protection, unitOfWork,
            (int)UploadStatus.Returned,
            now.AddDays(-options.ReturnedRetentionDays),
            "Returned",
            options.BatchSize,
            cancellationToken).ConfigureAwait(false);

        totalDeleted += await CleanupByStatusAsync(
            uploadRecordRepo, ossService, protection, unitOfWork,
            (int)UploadStatus.Pending,
            now.AddDays(-options.StalePendingRetentionDays),
            "StalePending",
            options.BatchSize,
            cancellationToken).ConfigureAwait(false);

        // Reconcile orphaned fingerprints (upload_record_id IS NULL) — lazy-validate each
        // against OSS and either keep, update path, or delete as zombie.
        await ReconcileOrphanedFingerprintsAsync(scope, options.BatchSize, cancellationToken).ConfigureAwait(false);

        // Reconcile legacy synthetic-hash fingerprint rows (hash holds a Guid written by
        // the pre-IKJFES fallback): recompute the real SHA-256 from the object when
        // readable, otherwise delete the zombie row. IKJFIW.
        await ReconcileSyntheticHashFingerprintsAsync(scope, options.BatchSize, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Fingerprint cleanup completed. Total records deleted: {TotalDeleted}", totalDeleted);
    }

    private async Task<int> CleanupByStatusAsync(
        IImageUploadRecordRepository uploadRecordRepo,
        IOssService ossService,
        ISourceObjectProtection protection,
        IUnitOfWork unitOfWork,
        int status,
        DateTimeOffset cutoff,
        string statusLabel,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var totalDeleted = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            var records = await uploadRecordRepo.GetExpiredRecordsAsync(status, cutoff, batchSize).ConfigureAwait(false);
            if (records.Count == 0) break;

            foreach (var record in records)
            {
                // Fingerprint upload_record_id is set to NULL by the DB foreign key (ON DELETE SET NULL);
                // the fingerprint itself is preserved for lazy validation / reconciliation.
                await uploadRecordRepo.DeleteAsync(record.Id).ConfigureAwait(false);
                await unitOfWork.SaveChangesAsync().ConfigureAwait(false);

                if (record.ImagePaths.Count > 0)
                {
                    await SafeDeleteOssFilesAsync(ossService, protection, record.ImagePaths.Select(e => e.Path), $"Cleanup-{statusLabel}").ConfigureAwait(false);
                }

                totalDeleted++;
            }
        }

        if (totalDeleted > 0)
        {
            _logger.LogInformation("Cleaned up {Count} {Status} upload records (cutoff: {Cutoff:yyyy-MM-dd})",
                totalDeleted, statusLabel, cutoff);
        }

        return totalDeleted;
    }

    // Reconciles orphaned fingerprints (upload_record_id IS NULL). Each fingerprint is
    // lazy-validated via ImageUploadDomainService.ValidateAndUpdateFingerprintAsync, which
    // HEAD-checks OSS and either keeps the path, updates it to a new prefix, or deletes the
    // zombie. REQ-RECON-01 ~ REQ-RECON-03.
    private async Task ReconcileOrphanedFingerprintsAsync(
        IServiceScope scope,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var fingerprintRepo = scope.ServiceProvider.GetRequiredService<IImageFingerprintRepository>();
        var domainService = scope.ServiceProvider.GetRequiredService<ImageUploadDomainService>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var totalReconciled = 0;
        var totalDeleted = 0;

        // Page by id: a fingerprint whose object still exists is kept and therefore matches the
        // orphan query again, so the next batch has to start after the last row of this one.
        Guid? afterId = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            var orphans = await fingerprintRepo.GetOrphanedAsync(batchSize, afterId).ConfigureAwait(false);
            if (orphans.Count == 0) break;
            afterId = orphans[^1].Id;

            foreach (var fp in orphans)
            {
                var kept = await domainService.ValidateAndUpdateFingerprintAsync(fp).ConfigureAwait(false);
                totalReconciled++;
                if (!kept) totalDeleted++;
            }

            try
            {
                await unitOfWork.SaveChangesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to persist orphan fingerprint reconciliation batch");
            }
        }

        if (totalReconciled > 0)
        {
            _logger.LogInformation("Reconciled {Reconciled} orphaned fingerprints (deleted {Deleted} zombies)",
                totalReconciled, totalDeleted);
        }
    }

    // Reconciles legacy synthetic-hash fingerprint rows (hash holds a Guid written by the
    // pre-IKJFES fallback). Rows are selected by Guid hash shape in batches, each row is
    // dispositioned via ImageUploadDomainService.ReconcileSyntheticFingerprintAsync, and
    // each batch is persisted before the next one is fetched. Every selected row leaves
    // the Guid-form set (hash repaired to real hex or row deleted), so the loop converges;
    // a failed batch is retried on the next cycle while rows keep their Guid form. IKJFIW.
    private async Task ReconcileSyntheticHashFingerprintsAsync(
        IServiceScope scope,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var fingerprintRepo = scope.ServiceProvider.GetRequiredService<IImageFingerprintRepository>();
        var domainService = scope.ServiceProvider.GetRequiredService<ImageUploadDomainService>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var totalRepaired = 0;
        var totalSuperseded = 0;
        var totalUnreadableDeleted = 0;
        var realHashesRepairedInThisRun = new HashSet<string>();

        while (!cancellationToken.IsCancellationRequested)
        {
            var rows = await fingerprintRepo.GetSyntheticHashRowsAsync(batchSize).ConfigureAwait(false);
            if (rows.Count == 0) break;

            foreach (var row in rows)
            {
                var outcome = await domainService
                    .ReconcileSyntheticFingerprintAsync(row, realHashesRepairedInThisRun)
                    .ConfigureAwait(false);
                switch (outcome)
                {
                    case SyntheticFingerprintReconcileOutcome.Repaired:
                        totalRepaired++;
                        break;
                    case SyntheticFingerprintReconcileOutcome.SupersededByExistingRow:
                        totalSuperseded++;
                        break;
                    case SyntheticFingerprintReconcileOutcome.DeletedUnreadableObject:
                        totalUnreadableDeleted++;
                        break;
                }
            }

            try
            {
                await unitOfWork.SaveChangesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to persist synthetic-hash fingerprint reconciliation batch; retrying next cycle");
                break;
            }
        }

        if (totalRepaired + totalSuperseded + totalUnreadableDeleted > 0)
        {
            _logger.LogInformation(
                "Synthetic-hash fingerprint reconciliation completed: {Repaired} repaired with real SHA-256, {Superseded} superseded by existing rows, {UnreadableDeleted} unreadable-object rows deleted",
                totalRepaired, totalSuperseded, totalUnreadableDeleted);
        }
    }

    private async Task SafeDeleteOssFilesAsync(IOssService ossService, ISourceObjectProtection protection, IEnumerable<string> paths, string operation)
    {
        foreach (var path in paths)
        {
            try
            {
                await protection.DeleteIfUnreferencedAsync(path, ossService).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete OSS file during {Operation}: {Path}", operation, path);
            }
        }
    }
}
