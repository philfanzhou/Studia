using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ruoyu.Study.Student.Service;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ArchiveFile(string Name, string Purpose, string Audience, string Sha256, byte[] Content)
{
    internal bool Valid()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 160 ||
            Name.Any(c => char.IsControl(c) || "/\\:\"<>|?*".Contains(c)) ||
            Content is not { Length: > 0 and <= 8 * 1024 * 1024 } ||
            Sha256 != Convert.ToHexStringLower(SHA256.HashData(Content))) return false;

        if (Audience is not ("student" or "teacher" or "private")) return false;
        if (Purpose is "answer" or "notes" && Audience == "student") return false;
        if (Purpose is not ("report" or "exercise" or "answer" or "notes")) return false;
        return Path.GetExtension(Name).ToLowerInvariant() switch
        {
            ".pdf" => Content.AsSpan().StartsWith("%PDF-"u8),
            ".html" or ".json" or ".md" => Audience == "private",
            _ => false
        };
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ArchiveRequest(Guid RequestId, int Subject, string Term, DateOnly AnalysisDate,
    int ExpectedRevision, string Reason, JsonElement Body, ArchiveFile[] Files,
    Guid? PreviousReport = null, int? PreviousRevision = null)
{
    internal bool Valid(bool revision)
    {
        if (RequestId == Guid.Empty || Subject is < 1 or > 9 || string.IsNullOrWhiteSpace(Term)
            || Term.Length > 64 || AnalysisDate == default || string.IsNullOrWhiteSpace(Reason) || Reason.Length > 512
            || (revision ? ExpectedRevision < 1 : ExpectedRevision != 0)
            || PreviousReport.HasValue != PreviousRevision.HasValue || PreviousReport == Guid.Empty || PreviousRevision is <= 0
            || Files is not { Length: <= 24 } || Files.Any(f => f is null || !f.Valid())
            || Files.DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Count() != Files.Length
            || Files.Sum(f => f.Content.Length) > 12 * 1024 * 1024
            || Body.ValueKind != JsonValueKind.Object || Encoding.UTF8.GetByteCount(Body.GetRawText()) > 524288
            || !HasText(Body, "title", 160) || !HasText(Body, "summary", 3000)
            || !HasText(Body, "scope", 3000)
            || !Body.TryGetProperty("findings", out var findings) || findings.ValueKind != JsonValueKind.Array
            || findings.GetArrayLength() > 50 || (findings.GetArrayLength() == 0 && !Files.Any(f => f.Purpose == "report")))
            return false;

        var evidence = Body.TryGetProperty("evidence", out var entries);
        if (evidence && entries.ValueKind != JsonValueKind.Object) return false;
        foreach (var finding in findings.EnumerateArray())
        {
            if (!HasText(finding, "title", 160) || !HasText(finding, "assessment", 3000)) return false;
            foreach (var field in new[] { "facts", "direction", "nextQuestion", "changeIf", "material" })
                if (finding.TryGetProperty(field, out _) && !HasText(finding, field, 4000)) return false;
            foreach (var field in new[] { "evidence", "comparison" })
            {
                if (!finding.TryGetProperty(field, out var links)) continue;
                if (links.ValueKind != JsonValueKind.Array || links.EnumerateArray().Any(link =>
                    link.ValueKind != JsonValueKind.String || !evidence ||
                    !entries.TryGetProperty(link.GetString()!, out var item) || item.ValueKind != JsonValueKind.Object)) return false;
            }
        }
        return true;
    }

    private static bool HasText(JsonElement node, string field, int limit) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(field, out var value)
        && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
        && value.GetString()!.Length <= limit;

    // Only these fields are authored for the portals. Raw evidence and tutoring references stay private.
    internal static object PublicBody(JsonElement body) => new
    {
        title = body.GetProperty("title"),
        summary = body.GetProperty("summary"),
        scope = body.GetProperty("scope"),
        findings = body.GetProperty("findings").EnumerateArray().Select(f =>
            new[] { "title", "facts", "assessment", "direction", "nextQuestion", "changeIf", "material" }
                .Where(k => f.TryGetProperty(k, out _)).ToDictionary(k => k, k => f.GetProperty(k)))
    };
}
