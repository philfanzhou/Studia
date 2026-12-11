using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;

namespace Ruoyu.Study.Student.Host.Services;

/// <summary>
/// Background worker that dequeues upload records, classifies their images
/// (all as "mistake" for now), and marks them as completed.
/// </summary>
public class ImageClassificationWorker : BackgroundService
{
    /// <summary>How many stale Processing records are reset back to Pending during startup recovery.</summary>
    private const int StaleRecordRecoveryLimit = 100;

    /// <summary>How many Pending records are enqueued for classification during startup recovery.</summary>
    private const int PendingEnqueueLimit = 1000;

    /// <summary>How many times a concurrent update is retried before the record is left alone.</summary>
    /// <remarks>The warning below repeats the attempt count as plain text so its log template stays a compile-time constant.</remarks>
    private const int MarkProcessingAttempts = 3;

    private readonly IServiceProvider _serviceProvider;
    private readonly IUploadAnalysisQueue _queue;
    private readonly ILogger<ImageClassificationWorker> _logger;

    public ImageClassificationWorker(
        IServiceProvider serviceProvider,
        IUploadAnalysisQueue queue,
        ILogger<ImageClassificationWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _queue = queue;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Image classification worker started");

        await RecoverPendingRecordsAsync().ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            Guid recordId;
            try
            {
                recordId = await _queue.DequeueAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            await ProcessRecordAsync(recordId, stoppingToken).ConfigureAwait(false);
        }

        _logger.LogInformation("Image classification worker stopped");
    }

    private async Task RecoverPendingRecordsAsync()
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var uploadRecordRepo = scope.ServiceProvider.GetRequiredService<IImageUploadRecordRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            // Reset stale Processing records back to Pending
            var staleRecords = await uploadRecordRepo.GetByStatusAsync((int)UploadStatus.Processing, StaleRecordRecoveryLimit).ConfigureAwait(false);
            var resetCount = 0;
            foreach (var record in staleRecords)
            {
                try
                {
                    record.Status = (int)UploadStatus.Pending;
                    record.UpdatedAt = DateTimeOffset.UtcNow;
                    await uploadRecordRepo.UpdateAsync(record).ConfigureAwait(false);
                    await unitOfWork.SaveChangesAsync().ConfigureAwait(false);
                    resetCount++;
                }
                catch (DbUpdateConcurrencyException)
                {
                    _logger.LogDebug("Stale record {RecordId} was already updated by another instance, skipping", record.Id);
                }
            }

            if (resetCount > 0)
            {
                _logger.LogInformation("Reset {Count} stale Processing records back to Pending", resetCount);
            }

            // Enqueue all Pending records
            var pendingRecords = await uploadRecordRepo.GetByStatusAsync((int)UploadStatus.Pending, PendingEnqueueLimit).ConfigureAwait(false);
            foreach (var record in pendingRecords)
            {
                _queue.Enqueue(record.Id);
            }

            if (pendingRecords.Count > 0)
            {
                _logger.LogInformation("Enqueued {Count} Pending records for classification", pendingRecords.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to recover pending records during startup");
        }
    }

    private async Task ProcessRecordAsync(Guid recordId, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var uploadRecordRepo = scope.ServiceProvider.GetRequiredService<IImageUploadRecordRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var classifier = scope.ServiceProvider.GetRequiredService<IImageClassifier>();

            var record = await uploadRecordRepo.GetByIdAsync(recordId).ConfigureAwait(false);
            if (record == null)
            {
                _logger.LogWarning("Upload record {RecordId} not found, skipping", recordId);
                return;
            }

            if (record.Status != (int)UploadStatus.Pending)
            {
                _logger.LogDebug("Upload record {RecordId} status is {Status}, skipping", recordId, record.Status);
                return;
            }

            if (record.ImagePaths == null || record.ImagePaths.Count == 0)
            {
                _logger.LogInformation("Upload record {RecordId} has no images, marking as Processing", recordId);
                await MarkProcessingAsync(record, uploadRecordRepo, unitOfWork).ConfigureAwait(false);
                return;
            }

            // Mark as Processing
            try
            {
                record.Status = (int)UploadStatus.Processing;
                record.UpdatedAt = DateTimeOffset.UtcNow;
                await uploadRecordRepo.UpdateAsync(record).ConfigureAwait(false);
                await unitOfWork.SaveChangesAsync().ConfigureAwait(false);
                _logger.LogDebug("Marked {RecordId} as Processing", recordId);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                _logger.LogDebug(ex, "Upload record {RecordId} has been modified by another instance, skipping", recordId);
                return;
            }

            // Classify images
            try
            {
                var result = await classifier.ClassifyAsync(record.StudentId, record.ImagePaths, cancellationToken).ConfigureAwait(false);
                if (result.Success)
                {
                    record.ImagePaths = result.ClassifiedImages;
                    _logger.LogInformation("Upload record {RecordId}: classified {Count} image(s) as mistake", recordId, result.ClassifiedImages.Count);
                }
                else
                {
                    _logger.LogWarning("Upload record {RecordId}: classification returned unsuccessful, keeping original paths", recordId);
                }

                await MarkProcessingAsync(record, uploadRecordRepo, unitOfWork).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                unitOfWork.DiscardChanges();
                // Log and continue — no Failed status, record stays Processing and will be retried on next startup
                _logger.LogError(ex, "Failed to classify upload record {RecordId}", recordId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error processing record {RecordId}", recordId);
        }
    }

    private async Task MarkProcessingAsync(ImageUploadRecordModel record, IImageUploadRecordRepository repo, IUnitOfWork uow)
    {
        for (int attempt = 0; attempt < MarkProcessingAttempts; attempt++)
        {
            record.Status = (int)UploadStatus.Processing;
            record.UpdatedAt = DateTimeOffset.UtcNow;
            await repo.UpdateAsync(record).ConfigureAwait(false);

            try
            {
                await uow.SaveChangesAsync().ConfigureAwait(false);
                return;
            }
            catch (DbUpdateConcurrencyException)
            {
                _logger.LogDebug("Concurrency updating record {RecordId}, attempt {Attempt}", record.Id, attempt + 1);
                // Re-fetch and retry
                var fresh = await repo.GetByIdAsync(record.Id).ConfigureAwait(false);
                if (fresh == null) return;
                record = fresh;
            }
        }
        _logger.LogWarning("Failed to mark record {RecordId} as completed after 3 attempts", record.Id);
    }
}
