using System.ComponentModel.DataAnnotations;

namespace TOOL_VIETSUB.Contracts;

public sealed record CloudTranslationCreateRequest(
    Guid RequestId,
    Guid? ProjectId,
    Guid? LocalJobId,
    [param: Required, StringLength(30)] string ProviderCode,
    [param: Required, StringLength(160)] string ModelId,
    [param: Required, StringLength(120)] string ProjectName,
    [param: Required, StringLength(20)] string SourceLanguage,
    [param: Required, StringLength(20)] string TargetLanguage,
    [param: StringLength(2400)] string ProjectSummary,
    [param: StringLength(2400)] string CharacterInstructions,
    [param: StringLength(1200)] string StyleInstructions,
    [param: StringLength(2400)] string ChapterContext,
    [param: Required, StringLength(20)] string Pass,
    IReadOnlyList<CloudTranslationGlossaryEntryRequest> Glossary,
    IReadOnlyList<CloudTranslationMemoryEntryRequest> TranslationMemory,
    IReadOnlyList<CloudTranslationCueRequest> Cues);

public sealed record CloudTranslationGlossaryEntryRequest(
    [param: Required, StringLength(200)] string SourceText,
    [param: Required, StringLength(200)] string TargetText,
    [param: StringLength(300)] string? Note);

public sealed record CloudTranslationMemoryEntryRequest(
    [param: Required, StringLength(500)] string SourceText,
    [param: Required, StringLength(800)] string TranslatedText,
    DateTime UpdatedAtUtc);

public sealed record CloudTranslationCueRequest(
    Guid CueId,
    long StartMilliseconds,
    long EndMilliseconds,
    [param: StringLength(60)] string Speaker,
    [param: Required, StringLength(2000)] string OriginalText,
    bool IsTarget,
    [param: Range(1, 5000)] int SuggestedMaximumCharacters,
    [param: StringLength(1200)] string? CandidateTranslation);

public sealed record CloudTranslationJobResponse(
    Guid TranslationJobId,
    Guid RequestId,
    string Status,
    string ProviderCode,
    string ModelId,
    long EstimatedInputTokens,
    long EstimatedOutputTokens,
    long? ActualInputTokens,
    long? ActualOutputTokens,
    long? CachedInputTokens,
    int ApiRequests,
    int RetryRequests,
    string? UsageSource,
    long RemainingTokens,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc,
    string? ErrorCode,
    string? ErrorMessage,
    IReadOnlyList<CloudTranslationItemResponse>? Items,
    bool Duplicate);

public sealed record CloudTranslationItemResponse(
    Guid CueId,
    string TranslatedText,
    double Confidence,
    IReadOnlyList<string> Warnings,
    bool WasReviewed,
    bool WasAutoRepaired);
