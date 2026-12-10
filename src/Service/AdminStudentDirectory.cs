using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Service;

internal static class AdminStudentDirectory
{
    // The admin key is a shared secret of 32 to 4096 printable ASCII characters.
    private const int MinApiKeyLength = 32;
    private const int MaxApiKeyLength = 4096;
    private const int MaxKeywordLength = 100;
    private const int MinPage = 1;
    private const int MaxPage = 100000;

    internal static void MapAdminStudentDirectory(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/admin/integrations/student-directory/search", SearchAsync);

    private static async Task<IResult> SearchAsync(HttpContext http, IConfiguration config, StudentDbContext db,
        string? q, int? page, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var secret = config["AdminStudentDirectory:EmendaApiKey"];
        if (string.IsNullOrWhiteSpace(secret) || secret.Length is < MinApiKeyLength or > MaxApiKeyLength || secret.Any(c => c < '!' || c > '~'))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        var header = http.Request.Headers["X-Studia-Admin-Api-Key"];
        if (header.Count != 1 || header[0] is not { Length: > 0 and <= MaxApiKeyLength } supplied ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(secret)),
                SHA256.HashData(Encoding.UTF8.GetBytes(supplied))))
            return Results.Unauthorized();

        var keyword = q?.Trim();
        var current = page ?? MinPage;
        if (string.IsNullOrEmpty(keyword) || keyword.Length > MaxKeywordLength || current is < MinPage or > MaxPage)
            return StudentHttpResponse.BadRequest("Send a name keyword of 1 to 100 characters and a valid page.");

        const int size = 20;
        var candidates = await db.StudentProfiles.Where(s => s.Name.Contains(keyword))
            .OrderBy(s => s.Name).ThenBy(s => s.Id)
            .Skip((current - 1) * size).Take(size + 1)
            .Select(s => new { s.Id, s.Name, s.Grade }).ToListAsync(ct);
        return StudentHttpResponse.Ok(new
        {
            items = candidates.Take(size),
            nextPage = candidates.Count > size && current < MaxPage ? current + 1 : (int?)null
        });
    }
}
