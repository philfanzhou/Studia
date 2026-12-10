using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Ruoyu.Study.Student.Service;

public sealed class MistakeIntegrationTrust
{
    public const string Section = "Student:Integration:Mistake";
    public string Issuer { get; private init; } = "urn:ruoyu:mistake";
    public string Audience { get; private init; } = "urn:ruoyu:student-integration";
    public string Subject { get; private init; } = "ruoyu.mistake";
    internal IReadOnlyDictionary<string, SecurityKey> Keys { get; private init; } = new Dictionary<string, SecurityKey>();

    public static MistakeIntegrationTrust Read(IConfiguration configuration)
    {
        var section = configuration.GetSection(Section);
        var keys = new Dictionary<string, SecurityKey>(StringComparer.Ordinal);
        foreach (var entry in section.GetSection("PublicKeys").GetChildren())
        {
            var kid = entry["KeyId"];
            if (kid is null || !Regex.IsMatch(kid, "^[A-Za-z0-9._-]{1,128}$") || keys.ContainsKey(kid))
                throw IntegrationConfiguration.Invalid(Section, "PublicKeys:KeyId");
            try
            {
                var pem = File.ReadAllText(entry["PublicKeyPath"] ?? "");
                if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal)) throw new CryptographicException();
                using var rsa = RSA.Create();
                rsa.ImportFromPem(pem);
                if (rsa.KeySize < 2048) throw new CryptographicException();
                keys.Add(kid, new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = kid });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or CryptographicException)
            {
                throw IntegrationConfiguration.Invalid(Section, "PublicKeys:PublicKeyPath");
            }
        }
        if (section.GetSection("PublicKeys").Value is not null ||
            section.AsEnumerable().Any(entry => entry.Key.Contains("PrivateKey", StringComparison.OrdinalIgnoreCase)))
            throw IntegrationConfiguration.Invalid(Section, "PublicKeys");
        return new MistakeIntegrationTrust
        {
            Issuer = IntegrationConfiguration.Text(section, Section, "Issuer", "urn:ruoyu:mistake"),
            Audience = IntegrationConfiguration.Text(section, Section, "Audience", "urn:ruoyu:student-integration"),
            Subject = IntegrationConfiguration.Text(section, Section, "Subject", "ruoyu.mistake"),
            Keys = keys
        };
    }
}
