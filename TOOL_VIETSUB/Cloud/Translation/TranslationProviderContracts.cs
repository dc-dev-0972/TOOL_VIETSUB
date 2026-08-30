namespace TOOL_VIETSUB.Cloud.Translation;

public enum TranslationPass
{
    Translate,
    Review,
}

public sealed record TranslationGlossaryEntry(
    string SourceText,
    string TargetText,
    string? Note = null);

public sealed record TranslationMemoryEntry(
    string SourceText,
    string TranslatedText,
    DateTime UpdatedAtUtc);

public sealed record TranslationCueInput(
    Guid CueId,
    long StartMilliseconds,
    long EndMilliseconds,
    string Speaker,
    string OriginalText,
    bool IsTarget,
    int SuggestedMaximumCharacters,
    string? CandidateTranslation = null);

public sealed record TranslationSceneRequest(
    string ProjectName,
    string SourceLanguage,
    string TargetLanguage,
    string ProjectSummary,
    string CharacterInstructions,
    string StyleInstructions,
    IReadOnlyList<TranslationGlossaryEntry> Glossary,
    IReadOnlyList<TranslationMemoryEntry> TranslationMemory,
    IReadOnlyList<TranslationCueInput> Cues,
    TranslationPass Pass,
    string ChapterContext = "");

public sealed record TranslationItemResult(
    Guid CueId,
    string TranslatedText,
    double Confidence,
    IReadOnlyList<string> Warnings,
    bool WasReviewed = false,
    bool WasAutoRepaired = false);

public sealed record TranslationUsage(
    long InputTokens = 0,
    long OutputTokens = 0,
    long CachedInputTokens = 0,
    int ApiRequests = 0,
    int RetryRequests = 0)
{
    public static TranslationUsage Empty { get; } = new();

    public TranslationUsage Add(TranslationUsage? other) => other is null
        ? this
        : new TranslationUsage(
            InputTokens + Math.Max(0, other.InputTokens),
            OutputTokens + Math.Max(0, other.OutputTokens),
            CachedInputTokens + Math.Max(0, other.CachedInputTokens),
            ApiRequests + Math.Max(0, other.ApiRequests),
            RetryRequests + Math.Max(0, other.RetryRequests));
}

public sealed record TranslationSceneResult(
    string ProviderId,
    string ModelId,
    string ModelVersion,
    IReadOnlyList<TranslationItemResult> Items,
    TranslationUsage? Usage = null);

public interface ITranslationProvider
{
    string ProviderId { get; }

    string ModelId { get; }

    bool SupportsContextualReview { get; }

    Task<TranslationSceneResult> TranslateAsync(
        TranslationSceneRequest request,
        CancellationToken cancellationToken);
}

public sealed class TranslationProviderException(
    string code,
    string message,
    bool retryable = true,
    Exception? innerException = null,
    TimeSpan? retryAfter = null,
    TranslationUsage? usage = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;

    public bool Retryable { get; } = retryable;

    public TimeSpan? RetryAfter { get; } = retryAfter;

    public TranslationUsage? Usage { get; } = usage;
}

public static class TranslationProviders
{
    public const string OpenAi = "openai";
    public const string Gemini = "gemini";
    public const string DeepSeek = "deepseek";
    public const string Groq = "groq";

    public static string Normalize(string? provider) => provider?.Trim().ToLowerInvariant() switch
    {
        OpenAi => OpenAi,
        Gemini => Gemini,
        DeepSeek => DeepSeek,
        Groq => Groq,
        _ => string.Empty,
    };

    public static bool IsSupported(string? provider) =>
        Normalize(provider) is OpenAi or Gemini or DeepSeek or Groq;
}
