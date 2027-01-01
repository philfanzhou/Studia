namespace Ruoyu.Study.Student.Domain.Services;

public static class SharedOriginalKeys
{
    public static bool IsStudentImage(string? key) => key is not null && !IsReservedOrUnsafe(key)
        && !key.StartsWith("uploads/homework/", StringComparison.OrdinalIgnoreCase)
        && !key.StartsWith("uploads/homework_assignments/", StringComparison.OrdinalIgnoreCase)
        && !key.StartsWith("uploads/staging/", StringComparison.OrdinalIgnoreCase)
        && (key.StartsWith("uploads/", StringComparison.Ordinal) || key.StartsWith("homework/", StringComparison.Ordinal));

    // File-backed stores can normalize casing, separators and dot segments, unlike exact-key S3.
    public static bool IsReservedOrUnsafe(string? key) => string.IsNullOrWhiteSpace(key) || key.Contains('\\') || key.Contains('%') || key.Any(char.IsControl)
        || key.Split('/').Any(segment => segment is "" or "." or "..") || key.StartsWith("uploads/originals/", StringComparison.OrdinalIgnoreCase);
}
