namespace Ruoyu.Study.Student.Domain.Models;

/// <summary>Names taken from Doctheca when a listening session is created; kept even if Doctheca later renames or restructures.</summary>
public sealed record TextbookListeningSnapshot(string DocumentTitle, string ScopePath, string NodePath, string LevelName, string FileName);
