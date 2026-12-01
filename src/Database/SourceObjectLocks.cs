using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Ruoyu.Study.Student.Database;

internal static class SourceObjectLocks
{
    internal static StudentDbContext FreshContext(StudentDbContext context) =>
        new(new DbContextOptionsBuilder<StudentDbContext>(context.ContextOptions).UseNpgsql(context.Database.GetConnectionString(),
            options => options.CommandTimeout(30)).Options);

    internal static async Task AcquireAsync(StudentDbContext context, IEnumerable<string> keys, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", cancellationToken);
        foreach (var key in keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            // Hash collisions serialize extra keys; the reference check still compares exact logical keys.
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes("Student/source-key/v1\0" + key));
            var lockId = BinaryPrimitives.ReadInt64BigEndian(digest);
            await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", cancellationToken);
        }
    }
}
