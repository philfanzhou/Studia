using System.Collections.Immutable;

namespace Ruoyu.Study.Common.Constants;

public static class SubjectConstants
{
    public const string DateFormat = "yyyy-MM-dd";

    public static ImmutableArray<(int Value, string Name, string DisplayName)> Available { get; } =
    [
        (1, "CHINESE", "语文"),
        (2, "MATHEMATICS", "数学"),
        (3, "ENGLISH", "英语"),
        (4, "PHYSICS", "物理"),
        (5, "CHEMISTRY", "化学"),
        (6, "BIOLOGY", "生物"),
        (7, "HISTORY", "历史"),
        (8, "GEOGRAPHY", "地理"),
        (9, "POLITICS", "政治"),
    ];

    public static bool IsValid(int subject) => Available.Any(option => option.Value == subject);
}
