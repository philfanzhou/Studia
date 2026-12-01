namespace Ruoyu.Study.Student.Domain.Services;

public static class SharedOriginalKeys
{
    // File-backed stores can normalize casing, separators and dot segments, unlike exact-key S3.
    public static bool IsReservedOrUnsafe(string? key) => string.IsNullOrWhiteSpace(key) || key.Contains('\\') || key.Contains('%') || key.Any(char.IsControl)
        || key.Split('/').Any(segment => segment is "" or "." or "..") || key.StartsWith("uploads/originals/", StringComparison.OrdinalIgnoreCase);
}
