using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TOOL_VIETSUB.Contracts;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Models;

namespace TOOL_VIETSUB.Cloud.Translation;

public sealed class CloudTranslationJobService(
    ToolVietSubDbContext database,
    CloudAccessService cloudAccess,
    CloudTranslationPayloadProtector payloadProtector,
    IOptions<CloudTranslationOptions> options)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly CloudTranslationOptions _options = options.Value;

    public async Task<CloudAccessResult<CloudTranslationJobResponse>> CreateAsync(
        Guid userId,
        CloudTranslationCreateRequest request,
        CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return CloudAccessResult<CloudTranslationJobResponse>.Failure(
                "CLOUD_TRANSLATION_DISABLED",
                "Dịch Cloud đang tạm dừng để bảo trì. Vui lòng thử lại sau.");
        }

        var normalized = NormalizeAndValidate(request);
        if (!normalized.Succeeded)
        {
            return CloudAccessResult<CloudTranslationJobResponse>.Failure(
                normalized.ErrorCode!, normalized.ErrorMessage!);
        }

        var scene = normalized.Value!;
        var requestJson = JsonSerializer.Serialize(scene, JsonOptions);
        var requestHash = ComputeRequestHash(
            request.ProjectId,
            request.LocalJobId,
            request.ProviderCode,
            request.ModelId,
            requestJson);

        var existing = await database.CloudTranslationJobs.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.UserId == userId && item.RequestId == request.RequestId,
                cancellationToken);
        if (existing is not null)
        {
            return await MapExistingAsync(existing, requestHash, cancellationToken);
        }

        var activeCount = await database.CloudTranslationJobs.AsNoTracking()
            .CountAsync(item => item.UserId == userId
                && (item.StatusCode == CloudTranslationJobStatuses.Queued
                    || item.StatusCode == CloudTranslationJobStatuses.Processing
                    || item.StatusCode == CloudTranslationJobStatuses.Settling),
                cancellationToken);
        if (activeCount >= _options.MaximumActiveJobsPerUser)
        {
            return CloudAccessResult<CloudTranslationJobResponse>.Failure(
                "CLOUD_TRANSLATION_CONCURRENCY_LIMIT",
                $"Tài khoản chỉ được chạy đồng thời tối đa {_options.MaximumActiveJobsPerUser} tác vụ dịch Cloud.");
        }

        var estimate = EstimateUsage(scene);
        var authorization = await cloudAccess.AuthorizeAsync(
            userId,
            new AuthorizeCloudAccessRequest(
                request.RequestId,
                request.ProjectId,
                request.LocalJobId,
                "TRANSLATION",
                request.ProviderCode,
                request.ModelId,
                estimate.ReservedInputTokens,
                estimate.ReservedOutputTokens),
            cancellationToken);
        if (!authorization.Succeeded)
        {
            return CloudAccessResult<CloudTranslationJobResponse>.Failure(
                authorization.ErrorCode!, authorization.ErrorMessage!);
        }

        var nowUtc = DateTime.UtcNow;
        var job = new CloudTranslationJob
        {
            TranslationJobId = Guid.NewGuid(),
            RequestId = request.RequestId,
            UserId = userId,
            ProjectId = request.ProjectId,
            LocalJobId = request.LocalJobId,
            ReservationId = authorization.Value!.ReservationId,
            ProviderCode = TranslationProviders.Normalize(request.ProviderCode),
            ModelId = request.ModelId.Trim(),
            StatusCode = CloudTranslationJobStatuses.Queued,
            RequestHash = requestHash,
            EncryptedRequestPayload = payloadProtector.Protect(requestJson),
            EstimatedInputUnits = estimate.ReservedInputTokens,
            EstimatedOutputUnits = estimate.ReservedOutputTokens,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
        };
        database.CloudTranslationJobs.Add(job);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            database.ChangeTracker.Clear();
            existing = await database.CloudTranslationJobs.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.UserId == userId && item.RequestId == request.RequestId,
                    cancellationToken);
            if (existing is not null)
            {
                return await MapExistingAsync(existing, requestHash, cancellationToken);
            }

            await cloudAccess.ReleaseAsync(
                userId,
                authorization.Value.ReservationId,
                CancellationToken.None);
            throw;
        }

        return CloudAccessResult<CloudTranslationJobResponse>.Success(
            await MapAsync(job, duplicate: false, cancellationToken));
    }

    public async Task<CloudAccessResult<CloudTranslationJobResponse>> GetAsync(
        Guid userId,
        Guid translationJobId,
        CancellationToken cancellationToken)
    {
        var job = await database.CloudTranslationJobs.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.TranslationJobId == translationJobId && item.UserId == userId,
                cancellationToken);
        return job is null
            ? CloudAccessResult<CloudTranslationJobResponse>.Failure(
                "CLOUD_TRANSLATION_JOB_NOT_FOUND", "Không tìm thấy tác vụ dịch Cloud.")
            : CloudAccessResult<CloudTranslationJobResponse>.Success(
                await MapAsync(job, duplicate: false, cancellationToken));
    }

    public async Task<CloudAccessResult<CloudTranslationJobResponse>> GetByRequestAsync(
        Guid userId,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        var job = await database.CloudTranslationJobs.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.RequestId == requestId && item.UserId == userId,
                cancellationToken);
        return job is null
            ? CloudAccessResult<CloudTranslationJobResponse>.Failure(
                "CLOUD_TRANSLATION_JOB_NOT_FOUND", "Không tìm thấy tác vụ dịch Cloud.")
            : CloudAccessResult<CloudTranslationJobResponse>.Success(
                await MapAsync(job, duplicate: true, cancellationToken));
    }

    public async Task<CloudAccessResult<CloudTranslationJobResponse>> CancelAsync(
        Guid userId,
        Guid translationJobId,
        CancellationToken cancellationToken)
    {
        CloudTranslationJob job;
        var releaseReservation = false;
        await using (var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken))
        {
            var existing = await database.CloudTranslationJobs.SingleOrDefaultAsync(
                item => item.TranslationJobId == translationJobId && item.UserId == userId,
                cancellationToken);
            if (existing is null)
            {
                return CloudAccessResult<CloudTranslationJobResponse>.Failure(
                    "CLOUD_TRANSLATION_JOB_NOT_FOUND", "Không tìm thấy tác vụ dịch Cloud.");
            }
            job = existing;

            if (job.StatusCode == CloudTranslationJobStatuses.Queued)
            {
                job.StatusCode = CloudTranslationJobStatuses.Cancelled;
                job.ErrorCode = "CLOUD_TRANSLATION_CANCELLED";
                job.ErrorMessage = "Tác vụ đã được hủy trước khi gọi nhà cung cấp Cloud.";
                job.CompletedAtUtc = DateTime.UtcNow;
                job.UpdatedAtUtc = job.CompletedAtUtc.Value;
                await database.SaveChangesAsync(cancellationToken);
                releaseReservation = true;
            }
            else if (!CloudTranslationJobStatuses.IsTerminal(job.StatusCode))
            {
                return CloudAccessResult<CloudTranslationJobResponse>.Failure(
                    "CLOUD_TRANSLATION_NOT_CANCELLABLE",
                    "Tác vụ đã bắt đầu gọi nhà cung cấp nên không thể đảm bảo hủy an toàn.");
            }
            else if (job.StatusCode == CloudTranslationJobStatuses.Cancelled)
            {
                releaseReservation = true;
            }

            await transaction.CommitAsync(cancellationToken);
        }

        if (releaseReservation)
        {
            var released = await cloudAccess.ReleaseAsync(
                userId,
                job.ReservationId,
                CancellationToken.None);
            if (!released.Succeeded)
            {
                return CloudAccessResult<CloudTranslationJobResponse>.Failure(
                    released.ErrorCode!, released.ErrorMessage!);
            }
        }

        return CloudAccessResult<CloudTranslationJobResponse>.Success(
            await MapAsync(job, duplicate: false, cancellationToken));
    }

    private async Task<CloudAccessResult<CloudTranslationJobResponse>> MapExistingAsync(
        CloudTranslationJob existing,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var existingHashBytes = Encoding.ASCII.GetBytes(existing.RequestHash);
        var requestHashBytes = Encoding.ASCII.GetBytes(requestHash);
        if (existingHashBytes.Length != requestHashBytes.Length
            || !CryptographicOperations.FixedTimeEquals(existingHashBytes, requestHashBytes))
        {
            return CloudAccessResult<CloudTranslationJobResponse>.Failure(
                "CLOUD_TRANSLATION_IDEMPOTENCY_CONFLICT",
                "RequestId dịch Cloud đã được sử dụng cho dữ liệu khác.");
        }

        return CloudAccessResult<CloudTranslationJobResponse>.Success(
            await MapAsync(existing, duplicate: true, cancellationToken));
    }

    private async Task<CloudTranslationJobResponse> MapAsync(
        CloudTranslationJob job,
        bool duplicate,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CloudTranslationItemResponse>? items = null;
        if (job.StatusCode == CloudTranslationJobStatuses.Succeeded
            && !string.IsNullOrWhiteSpace(job.EncryptedResultPayload)
            && (job.ResultExpiresAtUtc is null || job.ResultExpiresAtUtc > DateTime.UtcNow))
        {
            var result = JsonSerializer.Deserialize<TranslationSceneResult>(
                payloadProtector.Unprotect(job.EncryptedResultPayload),
                JsonOptions);
            items = result?.Items.Select(item => new CloudTranslationItemResponse(
                item.CueId,
                item.TranslatedText,
                item.Confidence,
                item.Warnings,
                item.WasReviewed,
                item.WasAutoRepaired)).ToArray();
        }

        var balance = await cloudAccess.GetBalanceAsync(
            job.UserId,
            CloudUsageUnits.LlmToken,
            cancellationToken);
        return new CloudTranslationJobResponse(
            job.TranslationJobId,
            job.RequestId,
            job.StatusCode,
            job.ProviderCode,
            job.ModelId,
            ToLong(job.EstimatedInputUnits),
            ToLong(job.EstimatedOutputUnits),
            job.ActualInputUnits is null ? null : ToLong(job.ActualInputUnits.Value),
            job.ActualOutputUnits is null ? null : ToLong(job.ActualOutputUnits.Value),
            job.CachedInputUnits is null ? null : ToLong(job.CachedInputUnits.Value),
            job.ApiRequestCount,
            job.RetryRequestCount,
            job.UsageSourceCode,
            balance.RemainingUnits,
            job.CreatedAtUtc,
            job.StartedAtUtc,
            job.CompletedAtUtc,
            job.ErrorCode,
            job.ErrorMessage,
            items,
            duplicate);
    }

    private CloudAccessResult<TranslationSceneRequest> NormalizeAndValidate(
        CloudTranslationCreateRequest request)
    {
        if (request.RequestId == Guid.Empty)
        {
            return Failure("CLOUD_TRANSLATION_REQUEST_ID_INVALID", "RequestId không hợp lệ.");
        }

        if (string.IsNullOrWhiteSpace(request.ProviderCode)
            || string.IsNullOrWhiteSpace(request.ModelId)
            || string.IsNullOrWhiteSpace(request.ProjectName)
            || string.IsNullOrWhiteSpace(request.SourceLanguage)
            || string.IsNullOrWhiteSpace(request.TargetLanguage)
            || string.IsNullOrWhiteSpace(request.Pass))
        {
            return Failure("CLOUD_TRANSLATION_REQUEST_INVALID", "Thông tin tác vụ dịch Cloud chưa đầy đủ.");
        }

        var provider = TranslationProviders.Normalize(request.ProviderCode);
        if (!TranslationProviders.IsSupported(provider))
        {
            return Failure("CLOUD_PROVIDER_UNSUPPORTED", "Nhà cung cấp Cloud chưa được hỗ trợ.");
        }

        var pass = request.Pass.Trim().ToUpperInvariant() switch
        {
            "TRANSLATE" => TranslationPass.Translate,
            "REVIEW" => TranslationPass.Review,
            _ => (TranslationPass?)null,
        };
        if (pass is null)
        {
            return Failure("CLOUD_TRANSLATION_PASS_INVALID", "Chế độ dịch Cloud không hợp lệ.");
        }

        var cues = request.Cues ?? [];
        var glossary = request.Glossary ?? [];
        var memory = request.TranslationMemory ?? [];
        if (cues.Any(item => item is null)
            || glossary.Any(item => item is null)
            || memory.Any(item => item is null))
        {
            return Failure("CLOUD_TRANSLATION_CONTEXT_INVALID", "Ngữ cảnh dịch chứa phần tử không hợp lệ.");
        }

        var targetCount = cues.Count(item => item.IsTarget);
        if (cues.Count is 0 || cues.Count > _options.MaximumCues
            || targetCount is 0 || targetCount > _options.MaximumTargetCues
            || cues.Any(item => item.CueId == Guid.Empty
                || item.StartMilliseconds < 0
                || item.EndMilliseconds <= item.StartMilliseconds
                || string.IsNullOrWhiteSpace(item.OriginalText)
                || item.SuggestedMaximumCharacters is < 1 or > 5000)
            || cues.Select(item => item.CueId).Distinct().Count() != cues.Count)
        {
            return Failure("CLOUD_TRANSLATION_CUES_INVALID", "Danh sách câu phụ đề không hợp lệ.");
        }

        if (glossary.Count > 200 || memory.Count > 100
            || glossary.Any(item => string.IsNullOrWhiteSpace(item.SourceText)
                || string.IsNullOrWhiteSpace(item.TargetText))
            || memory.Any(item => string.IsNullOrWhiteSpace(item.SourceText)
                || string.IsNullOrWhiteSpace(item.TranslatedText)))
        {
            return Failure("CLOUD_TRANSLATION_CONTEXT_TOO_LARGE", "Ngữ cảnh dịch vượt quá giới hạn cho phép.");
        }

        var projectSummary = request.ProjectSummary ?? string.Empty;
        var characterInstructions = request.CharacterInstructions ?? string.Empty;
        var styleInstructions = request.StyleInstructions ?? string.Empty;
        var chapterContext = request.ChapterContext ?? string.Empty;
        var totalCharacters = request.ProjectName.Length
            + projectSummary.Length
            + characterInstructions.Length
            + styleInstructions.Length
            + chapterContext.Length
            + cues.Sum(item => item.OriginalText.Length + (item.CandidateTranslation?.Length ?? 0))
            + glossary.Sum(item => item.SourceText.Length + item.TargetText.Length + (item.Note?.Length ?? 0))
            + memory.Sum(item => item.SourceText.Length + item.TranslatedText.Length);
        if (totalCharacters > _options.MaximumRequestCharacters)
        {
            return Failure("CLOUD_TRANSLATION_REQUEST_TOO_LARGE", "Nội dung dịch vượt quá giới hạn an toàn.");
        }

        return CloudAccessResult<TranslationSceneRequest>.Success(new TranslationSceneRequest(
            request.ProjectName.Trim(),
            request.SourceLanguage.Trim(),
            request.TargetLanguage.Trim(),
            projectSummary.Trim(),
            characterInstructions.Trim(),
            styleInstructions.Trim(),
            glossary.Select(item => new TranslationGlossaryEntry(
                item.SourceText.Trim(), item.TargetText.Trim(), item.Note?.Trim())).ToArray(),
            memory.Select(item => new TranslationMemoryEntry(
                item.SourceText.Trim(), item.TranslatedText.Trim(), item.UpdatedAtUtc)).ToArray(),
            cues.Select(item => new TranslationCueInput(
                item.CueId,
                item.StartMilliseconds,
                item.EndMilliseconds,
                item.Speaker?.Trim() ?? string.Empty,
                item.OriginalText.Trim(),
                item.IsTarget,
                item.SuggestedMaximumCharacters,
                item.CandidateTranslation?.Trim())).ToArray(),
            pass.Value,
            chapterContext.Trim()));
    }

    internal static CloudUsageEstimate EstimateUsage(TranslationSceneRequest request)
    {
        const int providerMaximumAttempts = 3;
        var promptCharacters = TranslationPromptBuilder.SystemPrompt.Length
            + TranslationPromptBuilder.JsonOutputInstruction.Length
            + TranslationPromptBuilder.BuildUserPrompt(request).Length;
        var estimatedInput = Math.Max(128L, (long)Math.Ceiling(promptCharacters / 2d));
        var expectedOutputCharacters = request.Cues
            .Where(item => item.IsTarget)
            .Sum(item => Math.Max(32, item.SuggestedMaximumCharacters));
        var estimatedOutput = Math.Max(256L, (long)Math.Ceiling(expectedOutputCharacters * 1.5d) + 180);
        return new CloudUsageEstimate(
            estimatedInput,
            estimatedOutput,
            checked(estimatedInput * providerMaximumAttempts),
            checked(estimatedOutput * providerMaximumAttempts));
    }

    private static string ComputeRequestHash(
        Guid? projectId,
        Guid? localJobId,
        string providerCode,
        string modelId,
        string requestJson)
    {
        var canonical = string.Join('\n',
            projectId?.ToString("D") ?? string.Empty,
            localJobId?.ToString("D") ?? string.Empty,
            TranslationProviders.Normalize(providerCode),
            modelId.Trim(),
            requestJson);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    private static long ToLong(decimal value) => decimal.ToInt64(decimal.Truncate(value));

    private static CloudAccessResult<TranslationSceneRequest> Failure(string code, string message) =>
        CloudAccessResult<TranslationSceneRequest>.Failure(code, message);
}

public sealed record CloudUsageEstimate(
    long FallbackInputTokens,
    long FallbackOutputTokens,
    long ReservedInputTokens,
    long ReservedOutputTokens);
