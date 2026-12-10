using Microsoft.Extensions.Configuration;

namespace Ruoyu.Study.Student.Service;

/// <summary>Shared readers for the integration configuration sections.</summary>
internal static class IntegrationConfiguration
{
    /// <summary>Reads a text setting, rejecting blank or whitespace-bearing values.</summary>
    internal static string Text(IConfiguration section, string sectionName, string key, string fallback)
    {
        var value = section[key] ?? fallback;
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsWhiteSpace)) throw Invalid(sectionName, key);
        return value;
    }

    /// <summary>Builds the shared "invalid or incomplete" configuration error.</summary>
    internal static InvalidOperationException Invalid(string sectionName, string key) =>
        new($"{sectionName}:{key} is invalid or incomplete.");
}
