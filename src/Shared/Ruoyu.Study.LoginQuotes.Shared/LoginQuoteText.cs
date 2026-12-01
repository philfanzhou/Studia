using System.Globalization;

namespace Ruoyu.Study.LoginQuotes;

/// <summary>
/// The rules every Portal's sign-in line follows (ADR-0030 consequences): 2–40 visible characters,
/// unique by exact text, from the AI or added by hand.
/// </summary>
public static class LoginQuoteText
{
    /// <summary>Longest line a sign-in page title shows well.</summary>
    public const int MaxLength = 40;

    public const string SourceAi = "ai";
    public const string SourceManual = "manual";

    /// <summary>The line as stored: invisible characters removed, trimmed, inner whitespace collapsed; null when it cannot be a line.</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Invisible format and control characters would let look-alike lines pass the unique index.
        var visible = new string(text.Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control) || char.IsWhiteSpace(c)).ToArray());
        var collapsed = string.Join(' ', visible.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return collapsed.Length is >= 2 and <= MaxLength ? collapsed : null;
    }
}
