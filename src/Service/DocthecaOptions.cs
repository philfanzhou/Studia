namespace Ruoyu.Study.Student.Service;

/// <summary>Doctheca internal read API (trusted network, anonymous). An empty base address means not configured.</summary>
public sealed class DocthecaOptions
{
    public const string SectionName = "Doctheca";

    public string? BaseUrl { get; set; }
}
