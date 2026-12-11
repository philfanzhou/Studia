namespace Ruoyu.Study.Student.Service;

/// <summary>Lexarbor 词库错误码（IKKT4U/IKKT4V）。客户端把 Lexarbor 的 404/422/5xx/429/超时映射为本服务固定错误码，不透传原文。</summary>
public static class VocabularyCatalogErrorCodes
{
    public const string BookNotFound = "VOCAB_BOOK_NOT_FOUND";
    public const string BookDisabled = "VOCAB_BOOK_DISABLED";
    public const string UnitNotFound = "VOCAB_UNIT_NOT_FOUND";
    public const string AudioUnavailable = "VOCAB_AUDIO_UNAVAILABLE";
    public const string CatalogUnavailable = "VOCAB_CATALOG_UNAVAILABLE";
}

/// <summary>
/// The fixed vocabulary catalog error code and English descriptions shared by the catalog clients and
/// the catalog endpoints. The descriptions never quote an upstream response body.
/// </summary>
internal static class VocabularyCatalogErrorTexts
{
    internal const string NotebookInvalidCode = "VOCAB_NOTEBOOK_INVALID";
    internal const string BookNotFoundText = "The vocabulary book was not found.";
    internal const string UnitNotFoundText = "The vocabulary unit was not found.";
    internal const string BookDisabledText = "The vocabulary book is disabled.";
    internal const string CatalogUnavailableText = "The vocabulary catalog is temporarily unavailable.";
    internal const string NotebookInvalidText = "The notebook word or meaning is missing or too long.";
}

/// <summary>
/// 词库访问错误。ErrorCode 为本服务固定错误码；Retryable 标记 5xx/429/超时/网络故障这类
/// 暂时不可用。Message 为固定英文描述，不包含 Lexarbor 响应体内容。
/// </summary>
public sealed class LexarborCatalogException : Exception
{
    public string ErrorCode { get; }

    public bool Retryable { get; }

    public LexarborCatalogException(string errorCode, bool retryable, string message) : base(message)
    {
        ErrorCode = errorCode;
        Retryable = retryable;
    }
}

/// <summary>Lexarbor 客户端配置。BaseUrl 为空表示未配置（调用时返回 VOCAB_CATALOG_UNAVAILABLE）。</summary>
public sealed class LexarborOptions
{
    public const string SectionName = "Lexarbor";

    /// <summary>Lexarbor 基地址（内网，如 http://lexarbor:5008）；从 Consul/环境变量读取，默认空。</summary>
    public string BaseUrl { get; set; } = string.Empty;

    public string ApiKey { get; set; } = string.Empty;

    public bool AllowInsecureHttp { get; set; }

    /// <summary>
    /// Lexarbor 补充词书（ADR-0027，与 Lexarbor 的 MeaningSubmissions:BookId 相同）。它只收审核通过的生词本释义，
    /// 不出现在计划可选书单中，也不能作为计划范围；空 = 不过滤。
    /// </summary>
    public string SupplementaryBookId { get; set; } = string.Empty;
}
