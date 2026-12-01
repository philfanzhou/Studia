using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Common.Ai;

namespace Ruoyu.Study.LoginQuotes;

/// <summary>The AI provider for candidate sign-in lines (section <c>LoginQuoteAi</c>); optional.</summary>
public sealed class LoginQuoteAiOptions : AiClientOptions
{
    public const string SectionName = "LoginQuoteAi";

    /// <summary>One attempt of at most 25 s keeps a console request well inside a 60 s budget.</summary>
    public LoginQuoteAiOptions()
    {
        TimeoutSeconds = 25;
        MaxRetries = 0;
    }

    /// <summary>Usable only with a key, an absolute http(s) base address and a model.</summary>
    public bool IsUsable => IsConfigured && !string.IsNullOrWhiteSpace(Model)
        && Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}

/// <summary>Who reads a Portal's sign-in page, as the prompt describes them.</summary>
/// <param name="Readers">For example 中小学生.</param>
/// <param name="Work">What the readers do on the site, in one sentence.</param>
/// <param name="Avoid">Topics the lines must stay away from.</param>
public sealed record LoginQuoteAudience(string Readers, string Work, string Avoid)
{
    public static readonly LoginQuoteAudience Students = new("中小学生",
        "拍照上传错题、老师确认后订正、按计划背单词、听课文", "成绩排名、考试焦虑或家长压力");

    public static readonly LoginQuoteAudience Teachers = new("中小学教师",
        "逐条审核学生的错题、批阅作业、查看打卡进度、为学生安排背单词计划", "加班、业绩考核或对学生的负面评价");
}

public sealed class LoginQuoteGenerationException(string kind) : Exception(kind)
{
    public string Kind { get; } = kind;
}

/// <summary>
/// Asks the configured OpenAI-compatible model for candidate sign-in lines. Candidates are not
/// stored: an administrator picks which ones join the pool.
/// </summary>
public sealed class LoginQuoteGenerator(OpenAiCompatibleClient? client, LoginQuoteAiOptions options, LoginQuoteAudience audience, ILogger<LoginQuoteGenerator> logger)
{
    public const int MaxCount = 20;
    public const int MaxThemeLength = 60;

    public bool IsConfigured => client is not null && options.IsUsable;

    public async Task<IReadOnlyList<string>> GenerateAsync(int count, string? theme, IReadOnlyCollection<string> existing, CancellationToken ct)
    {
        if (!IsConfigured) throw new LoginQuoteGenerationException("ai_not_configured");

        var prompt = $"""
            为一个学习网站的登录页写 {count} 句激励语，读者是{audience.Readers}。他们在网站上{audience.Work}。
            要求：每句不超过 {LoginQuoteText.MaxLength} 个字，可以用一个逗号分成两个短句；语气温暖、具体、积极，不说教，不用感叹号堆砌；
            不涉及{audience.Avoid}；彼此不要重复。
            {(string.IsNullOrWhiteSpace(theme) ? "" : $"这一批的主题：{theme.Trim()}。")}
            只输出一个 JSON 字符串数组，不要任何其他文字。
            """;
        var body = new
        {
            model = options.Model,
            temperature = 0.9,
            max_tokens = 1500,
            messages = new object[]
            {
                new { role = "system", content = "你是一位擅长写简短中文激励语的教育产品文案。" },
                new { role = "user", content = prompt },
            },
        };

        string raw;
        try
        {
            raw = await client!.CallAsync(body, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Login quote generation failed: {Error}", ex.GetType().Name);
            throw new LoginQuoteGenerationException("ai_unavailable");
        }

        var lines = Parse(raw);
        if (lines is null)
        {
            logger.LogWarning("Login quote generation returned no readable list");
            throw new LoginQuoteGenerationException("ai_invalid_response");
        }

        var known = new HashSet<string>(existing, StringComparer.Ordinal);
        return lines.Select(LoginQuoteText.Normalize).OfType<string>().Where(known.Add).Take(count).ToList();
    }

    /// <summary>
    /// The strings of the first JSON array in the model's answer that holds strings, or null when
    /// there is none. Brackets in a preamble or code fences around the array are tolerated.
    /// </summary>
    public static IReadOnlyList<string>? Parse(string raw)
    {
        string? content;
        try
        {
            content = JsonSerializer.Deserialize<OpenAiApiResponse>(raw)?.Choices?.FirstOrDefault()?.Message?.Content;
        }
        catch (JsonException)
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(content)) return null;

        for (var start = content.IndexOf('['); start >= 0; start = content.IndexOf('[', start + 1))
        {
            try
            {
                var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(content[start..]));
                using var array = JsonDocument.ParseValue(ref reader);
                if (array.RootElement.ValueKind != JsonValueKind.Array) continue;
                var lines = array.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
                if (lines.Count > 0) return lines;
            }
            catch (JsonException)
            {
                // Not an array of strings from here; try the next bracket.
            }
        }
        return null;
    }
}
