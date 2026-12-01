using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database;

public sealed class SourceObjectProtection : ISourceObjectProtection
{
    private readonly StudentDbContext _context;
    private readonly ILogger<SourceObjectProtection> _logger;
    public SourceObjectProtection(StudentDbContext context, ILogger<SourceObjectProtection> logger)
    { _context = context; _logger = logger; }

    public async Task<bool> DeleteIfUnreferencedAsync(string key, IOssService oss, CancellationToken cancellationToken = default)
    {
        if (Domain.Services.SharedOriginalKeys.IsReservedOrUnsafe(key)) return false;
        try
        {
            await using var context = SourceObjectLocks.FreshContext(_context);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var affectedKeys = ThumbnailHelper.IsThumbnailPath(key) ? new[] { key } :
                ThumbnailHelper.GetAllThumbnailPaths(key).Append(key).ToArray();
            await SourceObjectLocks.AcquireAsync(context, affectedKeys, cancellationToken);
            foreach (var affectedKey in affectedKeys)
            {
                var referenced = await context.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM image_upload_record r,
                  jsonb_array_elements(upload_revision_paths(r.image_paths)) e
                  WHERE e->>0=upload_revision_text({affectedKey})) AS "Value"
                """).SingleAsync(cancellationToken);
                if (referenced) { Deferred(key, "ReferencedSource"); return false; }
            }
            cancellationToken.ThrowIfCancellationRequested();
            // IOssService has no cancellation API. Never abandon the actual Delete task and release its lock early.
            var deleted = await oss.DeleteAsync(key).ConfigureAwait(false);
            if (!deleted) Deferred(key, "ObjectDeleteRejected");
            return deleted;
        }
        catch (Exception)
        {
            Deferred(key, "ProtectionOrDeleteNotConfirmed");
            return false;
        }
    }

    private void Deferred(string key, string reason) => _logger.LogWarning(
        "Deferred source object cleanup: Reason={Reason}, ObjectId={ObjectId}", reason,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12]);
}
