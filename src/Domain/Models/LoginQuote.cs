namespace Ruoyu.Study.Student.Domain.Models;

/// <summary>
/// A motivational line in the student sign-in page's rotation pool (ADR-0030 consequences). Only
/// enabled lines are shown; one is picked at random each time the page opens. The line rules are
/// the shared <c>Ruoyu.Study.LoginQuotes.LoginQuoteText</c>.
/// </summary>
public sealed record LoginQuote(Guid Id, string Text, bool Enabled, string Source, DateTimeOffset CreatedAt);
