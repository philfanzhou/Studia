namespace Ruoyu.Study.Student.Service;

/// <summary>Lexarbor 词书（字段与 Lexarbor VocabularyBookDto 一致，camelCase JSON）。</summary>
public sealed record LexarborBook(
    string Id,
    string BookName,
    string? Description,
    string? Category,
    string? EducationLevel,
    string? Grade,
    string? Publisher,
    int? DisplayOrder,
    bool? Status,
    string? IconUrl);

/// <summary>启用词书的一个单元；wordCount/meaningCount 按去重释义/单词计数。</summary>
public sealed record LexarborUnit(string Id, int Number, string? Title, int WordCount, int MeaningCount);

/// <summary>Lexarbor 信封的内层数据容器（books / units 列表）。</summary>
internal sealed record LexarborBookList(List<LexarborBook> Books);

internal sealed record LexarborUnitList(List<LexarborUnit> Units);

/// <summary>One meaning of a word in an enabled Lexarbor book; keys are Lexarbor's own comparison keys.</summary>
public sealed record VocabCatalogMeaning(
    string WordId,
    string Word,
    string WordKey,
    string? PhoneticUk,
    string? PhoneticUs,
    string BookId,
    string BookName,
    string MeaningId,
    string? PartOfSpeech,
    string Meaning,
    string MeaningKey);
