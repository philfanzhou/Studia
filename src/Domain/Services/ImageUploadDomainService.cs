using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Common.Constants;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Domain.Services;

public enum UploadStatus
{
    Pending = 1,
    Processing = 2,
    Returned = 5
}

public class RemoveImageFromRecordResult
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public bool RecordDeleted { get; set; }
    public int RemainingImageCount { get; set; }
}

public enum SyntheticFingerprintReconcileOutcome
{
    Repaired = 0,
    SupersededByExistingRow = 1,
    DeletedUnreadableObject = 2,
    Deferred = 3
}

public class ImageUploadDomainService
{
    private const int MinPage = 1;
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;

    private readonly IImageUploadRecordRepository _uploadRecordRepository;
    private readonly IImageFingerprintRepository _imageFingerprintRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly bool _dedicatedBucket;
    private readonly IOssService _ossService;
    private readonly ISourceObjectProtection _sourceObjectProtection;
    private readonly IUploadAnalysisQueue _analysisQueue;
    private readonly ILogger<ImageUploadDomainService> _logger;

    public ImageUploadDomainService(
        IImageUploadRecordRepository uploadRecordRepository,
        IImageFingerprintRepository imageFingerprintRepository,
        IUnitOfWork unitOfWork,
        IOssService ossService,
        IUploadAnalysisQueue analysisQueue,
        ILogger<ImageUploadDomainService> logger,
        ISourceObjectProtection sourceObjectProtection,
        OssOptions? storageOptions = null)
    {
        _uploadRecordRepository = uploadRecordRepository;
        _imageFingerprintRepository = imageFingerprintRepository;
        _unitOfWork = unitOfWork;
        _ossService = ossService;
        _analysisQueue = analysisQueue;
        _logger = logger;
        _sourceObjectProtection = sourceObjectProtection;
        _dedicatedBucket = storageOptions?.DedicatedBucket ?? false;
    }

    private static string ComputeSha256Hash(byte[] imageBytes)
    {
        var hashBytes = SHA256.HashData(imageBytes);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private bool CanProbe(string key) => SharedOriginalKeys.IsStudentImage(key)
        || (!_dedicatedBucket && !SharedOriginalKeys.IsReservedOrUnsafe(key)
            && key.StartsWith(OssPathPrefixConstants.Mistakes, StringComparison.Ordinal));

    // Keep out-of-scope historical references. They cannot be disproved in this bucket.
    internal async Task<bool> ValidateAndUpdateFingerprintAsync(ImageFingerprintModel fingerprint)
    {
        if (!CanProbe(fingerprint.OssPath)) return true;

        // Step 1: HEAD-check the recorded oss_path.
        if (await _ossService.ObjectExistsAsync(fingerprint.OssPath).ConfigureAwait(false))
        {
            return true;
        }

        // Step 2: original path missing — try each configured prefix with the same suffix.
        var suffix = TryStripPrefix(fingerprint.OssPath, out var currentPrefix);
        if (suffix == null) return true;

        foreach (var prefix in OssPathPrefixConstants.All)
        {
            if (_dedicatedBucket || string.Equals(prefix, currentPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var candidatePath = prefix + suffix;
            if (CanProbe(candidatePath) && await _ossService.ObjectExistsAsync(candidatePath).ConfigureAwait(false))
            {
                // Step 3: found under another prefix — update the fingerprint path, keep it.
                var oldPath = fingerprint.OssPath;
                await _imageFingerprintRepository.UpdateOssPathAsync(oldPath, candidatePath).ConfigureAwait(false);
                fingerprint.OssPath = candidatePath;
                return true;
            }
        }

        // Step 4: object gone everywhere — delete the zombie fingerprint.
        await _imageFingerprintRepository.RemoveByOssPathAsync(fingerprint.OssPath).ConfigureAwait(false);
        return false;
    }

    // Strips the first matching configured prefix from ossPath and returns the suffix plus the
    // matched prefix. Returns null if no configured prefix matches.
    private string? TryStripPrefix(string ossPath, out string matchedPrefix)
    {
        foreach (var prefix in OssPathPrefixConstants.All)
        {
            if (ossPath.StartsWith(prefix, StringComparison.Ordinal))
            {
                matchedPrefix = prefix;
                return ossPath[prefix.Length..];
            }
        }
        matchedPrefix = string.Empty;
        return null;
    }

    // Reconciles a legacy synthetic-hash fingerprint row: the pre-IKJFES
    // CreateReturnedRecordAsync fallback wrote Guid.NewGuid().ToString() into hash
    // when the object download failed, so the row can never match a real duplicate
    // upload. The object bytes are re-read to recompute the real SHA-256:
    //   - readable and no existing (real hash, student) row → row hash repaired in place;
    //   - readable but an existing row already holds (real hash, student) → the Guid
    //     row is deleted (one fingerprint per student+hash invariant);
    //   - only confirmed missing objects permit deletion. Retry uncertain reads later.
    // IKJFIW. realHashesRepairedInThisRun carries the (studentId, realHash) keys
    // repaired earlier in the same worker pass: pending unsaved changes are not
    // visible to SQL queries, so without it two Guid rows of the same student
    // pointing at identical bytes would both be repaired within one batch.
    internal async Task<SyntheticFingerprintReconcileOutcome> ReconcileSyntheticFingerprintAsync(
        ImageFingerprintModel fingerprint,
        HashSet<string>? realHashesRepairedInThisRun = null)
    {
        if (!CanProbe(fingerprint.OssPath)) return SyntheticFingerprintReconcileOutcome.Deferred;
        string realHash;
        try
        {
            using var stream = await _ossService.DownloadAsync(fingerprint.OssPath).ConfigureAwait(false);
            var hashBytes = await SHA256.HashDataAsync(stream).ConfigureAwait(false);
            realHash = Convert.ToHexStringLower(hashBytes);
        }
        catch (Exception ex)
        {
            if (ex is FileNotFoundException or Minio.Exceptions.ObjectNotFoundException
                && !await ValidateAndUpdateFingerprintAsync(fingerprint).ConfigureAwait(false))
                return SyntheticFingerprintReconcileOutcome.DeletedUnreadableObject;

            _logger.LogWarning("Deferring fingerprint {Id} after {Error}", fingerprint.Id, ex.GetType().Name);
            return SyntheticFingerprintReconcileOutcome.Deferred;
        }

        var repairedEarlierInThisRun = realHashesRepairedInThisRun != null
            && realHashesRepairedInThisRun.Contains(BuildRealHashKey(fingerprint.StudentId, realHash));

        var existingRows = await _imageFingerprintRepository
            .GetByHashesAndStudentIdAsync(new List<string> { realHash }, fingerprint.StudentId)
            .ConfigureAwait(false);
        if (existingRows.Count > 0 || repairedEarlierInThisRun)
        {
            await _imageFingerprintRepository.RemoveByIdAsync(fingerprint.Id).ConfigureAwait(false);
            fingerprint.Hash = realHash;
            return SyntheticFingerprintReconcileOutcome.SupersededByExistingRow;
        }

        await _imageFingerprintRepository.UpdateHashAsync(fingerprint.Id, realHash).ConfigureAwait(false);
        fingerprint.Hash = realHash;
        realHashesRepairedInThisRun?.Add(BuildRealHashKey(fingerprint.StudentId, realHash));
        return SyntheticFingerprintReconcileOutcome.Repaired;
    }

    private static string BuildRealHashKey(string studentId, string hash) => $"{studentId}:{hash}";

    public async Task<ImageUploadRecordModel?> GetUploadRecordAsync(Guid id, string studentId)
    {
        return await _uploadRecordRepository.GetByIdAndStudentIdAsync(id, studentId);
    }

    public async Task<(List<ImageUploadRecordModel> Items, int TotalCount)> GetUploadRecordsAsync(
        string studentId, int status, int page, int pageSize)
    {
        if (page <= 0) page = MinPage;
        if (pageSize <= 0) pageSize = DefaultPageSize;
        if (pageSize > MaxPageSize) pageSize = MaxPageSize;

        return await _uploadRecordRepository.GetListAsync(studentId, status, page, pageSize);
    }

    public async Task<bool> DeleteUploadRecordAsync(Guid id, string studentId, bool deleteOssFiles = true)
    {
        var record = await _uploadRecordRepository.GetByIdAndStudentIdAsync(id, studentId);
        if (record == null) return false;

        if (record.Status == (int)UploadStatus.Processing) return false;

        var shouldDeleteOssFiles = deleteOssFiles;

        // Fingerprint upload_record_id is set to NULL by the DB foreign key (ON DELETE SET NULL);
        // the fingerprint itself is preserved for lazy validation / reconciliation.
        await _uploadRecordRepository.DeleteAsync(id);
        await _unitOfWork.SaveChangesAsync();

        if (shouldDeleteOssFiles && record.ImagePaths.Count > 0)
        {
            await SafeDeleteOssFilesAsync(record.ImagePaths.Select(e => e.Path), "DeleteUploadRecord");
        }

        return true;
    }

    public async Task<bool> DeleteUploadRecordAfterReviewAsync(Guid id, string studentId)
    {
        var record = await _uploadRecordRepository.GetByIdAndStudentIdAsync(id, studentId);
        if (record == null) return true; // Already deleted, treat as success

        // If the record still has images, keep it - those images haven't been processed yet
        if (record.ImagePaths != null && record.ImagePaths.Count > 0)
        {
            _logger.LogInformation(
                "Upload record {RecordId} still has {Count} remaining images after review, keeping record",
                id, record.ImagePaths.Count);
            return false;
        }

        // Fingerprint upload_record_id is set to NULL by the DB foreign key (ON DELETE SET NULL);
        // the fingerprint itself is preserved for lazy validation / reconciliation.
        await _uploadRecordRepository.DeleteAsync(id);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    public async Task<bool> ResetUploadRecordStatusAsync(Guid id, string studentId, UploadStatus targetStatus)
    {
        var record = await _uploadRecordRepository.GetByIdAndStudentIdAsync(id, studentId);
        if (record == null) return false;

        record.Status = (int)targetStatus;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        await _uploadRecordRepository.UpdateAsync(record);
        await _unitOfWork.SaveChangesAsync();

        if (targetStatus == UploadStatus.Pending)
        {
            _analysisQueue.Enqueue(id);
        }

        return true;
    }

    public class RemoveImagesFromRecordResult
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public bool RecordDeleted { get; set; }
        public int RemainingImageCount { get; set; }
    }

    public async Task<RemoveImagesFromRecordResult> RemoveImagesFromRecordAsync(Guid id, string studentId, List<string> imagePathsToRemove)
    {
        var record = await _uploadRecordRepository.GetByIdAndStudentIdAsync(id, studentId);
        if (record == null)
        {
            return new RemoveImagesFromRecordResult
            {
                Success = false,
                ErrorMessage = "Record not found"
            };
        }

        if (record.Status == (int)UploadStatus.Processing)
        {
            return new RemoveImagesFromRecordResult
            {
                Success = false,
                ErrorMessage = "Record is being processed"
            };
        }

        // Remove matching image path entries from the record (match by Path property)
        var pathsToRemove = imagePathsToRemove.ToHashSet(StringComparer.Ordinal);
        var remainingImagePaths = record.ImagePaths.Where(p => !pathsToRemove.Contains(p.Path)).ToList();
        var imagesToDelete = record.ImagePaths.Where(p => pathsToRemove.Contains(p.Path)).ToList();

        if (remainingImagePaths.Count == 0)
        {
            // No remaining images, delete the entire record
            await _imageFingerprintRepository.RemoveByUploadRecordIdAsync(id);
            await _uploadRecordRepository.DeleteAsync(id);
            await _unitOfWork.SaveChangesAsync();

            if (imagesToDelete.Count > 0)
            {
                await SafeDeleteOssFilesAsync(imagesToDelete.Select(e => e.Path), "RemoveImagesFromRecord");
            }

            return new RemoveImagesFromRecordResult
            {
                Success = true,
                RecordDeleted = true,
                RemainingImageCount = 0
            };
        }

        // Update the record with remaining images
        record.ImagePaths = remainingImagePaths;
        record.UpdatedAt = DateTimeOffset.UtcNow;

        // Remove related fingerprints
        foreach (var entry in imagesToDelete)
        {
            await _imageFingerprintRepository.RemoveByOssPathAsync(entry.Path);
        }

        await _uploadRecordRepository.UpdateAsync(record);
        await _unitOfWork.SaveChangesAsync();

        // Delete related OSS files
        if (imagesToDelete.Count > 0)
        {
            await SafeDeleteOssFilesAsync(imagesToDelete.Select(e => e.Path), "RemoveImagesFromRecord");
        }

        return new RemoveImagesFromRecordResult
        {
            Success = true,
            RecordDeleted = false,
            RemainingImageCount = remainingImagePaths.Count
        };
    }

    public async Task<RemoveImageFromRecordResult> RemoveImageFromRecordAsync(Guid id, string studentId, int imageIndex)
    {
        var record = await _uploadRecordRepository.GetByIdAndStudentIdAsync(id, studentId);
        if (record == null)
        {
            return new RemoveImageFromRecordResult { Success = false, Message = "Record not found" };
        }

        if (record.Status == (int)UploadStatus.Processing)
        {
            return new RemoveImageFromRecordResult { Success = false, Message = "Record is being processed, cannot delete images" };
        }

        if (imageIndex < 0 || imageIndex >= record.ImagePaths.Count)
        {
            return new RemoveImageFromRecordResult { Success = false, Message = "Invalid image index" };
        }

        var imageEntry = record.ImagePaths[imageIndex];

        if (record.ImagePaths.Count <= 1)
        {
            await _imageFingerprintRepository.RemoveByUploadRecordIdAsync(id);
            await _uploadRecordRepository.DeleteAsync(id);
            await _unitOfWork.SaveChangesAsync();

            await SafeDeleteOssFileAsync(imageEntry.Path, "RemoveImageFromRecord-last-image");

            return new RemoveImageFromRecordResult
            {
                Success = true,
                Message = "Last image deleted, record removed",
                RecordDeleted = true,
                RemainingImageCount = 0,
            };
        }

        record.ImagePaths.RemoveAt(imageIndex);
        record.UpdatedAt = DateTimeOffset.UtcNow;
        await _imageFingerprintRepository.RemoveByOssPathAsync(imageEntry.Path);
        await _uploadRecordRepository.UpdateAsync(record);
        await _unitOfWork.SaveChangesAsync();

        await SafeDeleteOssFileAsync(imageEntry.Path, "RemoveImageFromRecord");

        return new RemoveImageFromRecordResult
        {
            Success = true,
            Message = "Image deleted",
            RecordDeleted = false,
            RemainingImageCount = record.ImagePaths.Count,
        };
    }

    public async Task<List<ImageExistenceResult>> CheckImagesExistAsync(string studentId, List<string> imageHashes)
    {
        var hashes = imageHashes.Distinct(StringComparer.Ordinal).ToList();
        var existingFingerprints = await _imageFingerprintRepository.GetByHashesAndStudentIdAsync(hashes, studentId);
        var byHash = existingFingerprints.ToLookup(f => f.Hash, StringComparer.Ordinal);

        var results = new List<ImageExistenceResult>(imageHashes.Count);
        for (int i = 0; i < imageHashes.Count; i++)
        {
            var fp = byHash[imageHashes[i]].FirstOrDefault();
            results.Add(new ImageExistenceResult
            {
                ImageIndex = i,
                Exists = fp != null,
                UploadRecordId = fp?.UploadRecordId ?? Guid.Empty,
                CreatedAt = fp?.CreatedAt ?? DateTimeOffset.MinValue
            });
        }
        return results;
    }

    private static string NewImageFileName() => $"image_{Guid.NewGuid():N}.jpg";

    private void ObserveDeferredCleanup(Guid recordId, int? imageIndex, string path, string reason)
    {
        // A short identifier correlates observations without exposing object paths or content hashes.
        var objectId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12];
        _logger.LogWarning("Deferred OSS cleanup: RecordId={RecordId}, ImageIndex={ImageIndex}, Reason={Reason}, ObjectId={ObjectId}",
            recordId, imageIndex, reason, objectId);
    }

    private async Task PreserveOrCleanupCandidatesAsync(IEnumerable<string>? paths, bool commitAttempted, Guid recordId, string operation)
    {
        if (paths == null) return;
        foreach (var path in paths)
        {
            // SaveChanges may have committed before its response failed. Never infer rollback.
            if (commitAttempted)
            {
                ObserveDeferredCleanup(recordId, null, path, "CommitOutcomeNotConfirmed");
                continue;
            }
            try
            {
                if (!await _ossService.DeleteAsync(path))
                    ObserveDeferredCleanup(recordId, null, path, "UnpublishedCandidateCleanupRejected");
            }
            catch (Exception)
            {
                ObserveDeferredCleanup(recordId, null, path, "UnpublishedCandidateCleanupFailed:" + operation);
            }
        }
    }

    private static string BuildOssFolder(string studentId, Guid recordId)
    {
        var now = DateTimeOffset.UtcNow;
        return $"{studentId}/{now.Year}/{now.Month:D2}/{now.Day:D2}/{recordId}";
    }

    private async Task SafeDeleteOssFileAsync(string objectPath, string operation)
    {
        try
        {
            if (!await _sourceObjectProtection.DeleteIfUnreferencedAsync(objectPath, _ossService))
                ObserveDeferredCleanup(Guid.Empty, null, objectPath, "ProtectedObjectDeletionDeferred:" + operation);
        }
        catch (Exception)
        {
            ObserveDeferredCleanup(Guid.Empty, null, objectPath, "ObjectDeletionNotConfirmed:" + operation);
        }
    }

    private async Task SafeDeleteOssFilesAsync(IEnumerable<string> objectPaths, string operation)
    {
        foreach (var path in objectPaths)
        {
            await SafeDeleteOssFileAsync(path, operation);
        }
    }

    public async Task<bool> RotateUploadImageAsync(Guid id, string studentId, int imageIndex, int rotation)
    {
        var record = await _uploadRecordRepository.GetByIdAndStudentIdAsync(id, studentId);
        if (record == null) return false;

        if (imageIndex < 0 || imageIndex >= record.ImagePaths.Count) return false;

        // Normalize rotation to 0, 90, 180 or 270.
        rotation = rotation % 360;
        if (rotation < 0) rotation += 360;
        if (rotation is not (0 or 90 or 180 or 270)) return false;

        if (rotation == 0)
        {
            // A valid zero-degree rotation performs no writes.
            return true;
        }

        if (record.Status == (int)UploadStatus.Processing) return false;

        var oldPath = record.ImagePaths[imageIndex].Path;
        string? newPath = null;
        var commitAttempted = false;
        try
        {
            using var stream = await _ossService.DownloadAsync(oldPath);
            using var image = await GuardedImageDecoder.LoadAsync(stream);

            image.Rotate(rotation);
            var imageBytes = image.ToJpeg();

            // Copy-on-write: allocate a new key before replacing the database reference.
            var folder = BuildOssFolder(studentId, id);
            newPath = await _ossService.UploadAsync(imageBytes, NewImageFileName(), "image/jpeg", OssBucket.Uploads, folder);

            // Update image path and timestamp
            record.ImagePaths[imageIndex].Path = newPath;
            record.UpdatedAt = DateTimeOffset.UtcNow;

            // Remove old fingerprint, add new fingerprint
            if (!string.IsNullOrWhiteSpace(oldPath))
            {
                await _imageFingerprintRepository.RemoveByUploadRecordAndOssPathAsync(id, oldPath);
            }
            var newHash = ComputeSha256Hash(imageBytes);
            var newFingerprint = new ImageFingerprintModel
            {
                Id = Guid.NewGuid(),
                Hash = newHash,
                StudentId = studentId,
                UploadRecordId = id,
                ImageIndex = imageIndex,
                OssPath = newPath,
                CreatedAt = DateTimeOffset.UtcNow
            };
            await _imageFingerprintRepository.AddRangeAsync(new List<ImageFingerprintModel> { newFingerprint });

            // Publish the record and fingerprint together.
            await _uploadRecordRepository.UpdateAsync(record);
            commitAttempted = true;
            await _unitOfWork.SaveChangesAsync();
            ObserveDeferredCleanup(id, imageIndex, oldPath, "OldObjectMayHaveInflightReferences");
            return true;
        }
        catch (Exception ex)
        {
            _unitOfWork.DiscardChanges();
            await PreserveOrCleanupCandidatesAsync(newPath == null ? null : new[] { newPath }, commitAttempted, id, "RotateImage");
            _logger.LogError(ex, "Failed to rotate image: RecordId={RecordId}, ImageIndex={ImageIndex}", id, imageIndex);
            return false;
        }
    }

}
