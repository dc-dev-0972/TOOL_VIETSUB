using TOOL_VIETSUB_APP.Api;
using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Usage;

namespace TOOL_VIETSUB_APP.Translation;

public interface ILocalJobAwareTranslationProvider
{
    void BindJob(LocalJob job);
}

public sealed class ServerManagedTranslationProvider(
    IDesktopCloudAccessGateway cloudAccess,
    ProjectWorkspaceService workspace,
    ProjectManifest project,
    string providerId,
    string modelId)
    : ITranslationProvider, ILocalJobAwareTranslationProvider
{
    private static readonly TimeSpan MaximumWait = TimeSpan.FromMinutes(10);
    private readonly string _providerId = TranslationProviders.Normalize(providerId);
    private readonly SemaphoreSlim _settlementGate = new(1, 1);
    private LocalJob? _job;

    public string ProviderId => _providerId;

    public string ModelId { get; } = modelId;

    public bool SupportsContextualReview => true;

    public void BindJob(LocalJob job) => _job = job;

    public async Task<TranslationSceneResult> TranslateAsync(
        TranslationSceneRequest request,
        CancellationToken cancellationToken)
    {
        var localJob = _job ?? throw new InvalidOperationException(
            "Cloud translation provider has not been bound to a local job.");
        var settlement = new CloudUsageSettlement
        {
            RequestId = Guid.NewGuid(),
            ProviderCode = ProviderId,
            ModelId = ModelId,
            Status = "SUBMITTING",
        };
        await MutateSettlementAsync(
            () => localJob.CloudSettlements.Add(settlement),
            cancellationToken);

        CloudTranslationJobApiResponse response;
        try
        {
            response = await cloudAccess.CreateTranslationAsync(
                MapRequest(settlement.RequestId, localJob, request),
                cancellationToken);
            await ApplyResponseAsync(settlement, response, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await MutateSettlementAsync(() =>
            {
                settlement.Status = "SUBMISSION_UNKNOWN";
                settlement.ErrorMessage = "Không xác định Server đã nhận tác vụ trước khi thao tác bị hủy.";
                settlement.UpdatedAtUtc = DateTime.UtcNow;
            }, CancellationToken.None);
            throw;
        }
        catch (ApiClientException exception)
        {
            if (IsRetryableServerError(exception))
            {
                await MarkSubmissionUnknownAsync(settlement, exception.Message);
            }
            else
            {
                await MarkSubmissionFailureAsync(settlement, exception.Message);
            }
            throw new TranslationProviderException(
                exception.Code,
                exception.Message,
                IsRetryableServerError(exception),
                exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            await MarkSubmissionUnknownAsync(settlement, exception.Message);
            throw new TranslationProviderException(
                "CLOUD_CONTROL_UNAVAILABLE",
                "Không thể gửi tác vụ dịch Cloud tới Server.",
                retryable: true,
                exception);
        }

        var startedAt = DateTime.UtcNow;
        var delay = TimeSpan.FromMilliseconds(400);
        while (!IsTerminal(response.Status))
        {
            if (DateTime.UtcNow - startedAt > MaximumWait)
            {
                throw new TranslationProviderException(
                    "CLOUD_TRANSLATION_WAIT_TIMEOUT",
                    "Server vẫn đang xử lý tác vụ dịch Cloud. Có thể tiếp tục đồng bộ khi mở lại dự án.",
                    retryable: true);
            }

            try
            {
                await Task.Delay(delay, cancellationToken);
                response = await cloudAccess.GetTranslationAsync(
                    response.TranslationJobId,
                    cancellationToken);
                await ApplyResponseAsync(settlement, response, CancellationToken.None);
                delay = TimeSpan.FromMilliseconds(Math.Min(2000, delay.TotalMilliseconds * 1.4));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await TryCancelAsync(settlement, response.TranslationJobId);
                throw;
            }
            catch (Exception exception) when (exception is ApiClientException or HttpRequestException or TaskCanceledException)
            {
                await MutateSettlementAsync(() =>
                {
                    settlement.ErrorMessage = exception.Message;
                    settlement.UpdatedAtUtc = DateTime.UtcNow;
                }, CancellationToken.None);
                delay = TimeSpan.FromSeconds(2);
            }
        }

        if (response.Status == "SUCCEEDED" && response.Items is { Count: > 0 })
        {
            var usage = new TranslationUsage(
                Math.Max(0, response.ActualInputTokens ?? 0),
                Math.Max(0, response.ActualOutputTokens ?? 0),
                Math.Max(0, response.CachedInputTokens ?? 0),
                Math.Max(0, response.ApiRequests),
                Math.Max(0, response.RetryRequests));
            return new TranslationSceneResult(
                response.ProviderCode,
                response.ModelId,
                response.ModelId,
                response.Items.Select(item => new TranslationItemResult(
                    item.CueId,
                    item.TranslatedText,
                    item.Confidence,
                    item.Warnings,
                    item.WasReviewed,
                    item.WasAutoRepaired)).ToArray(),
                usage);
        }

        throw new TranslationProviderException(
            response.ErrorCode ?? "CLOUD_TRANSLATION_FAILED",
            response.ErrorMessage ?? "Server không hoàn thành được tác vụ dịch Cloud.",
            retryable: response.Status is "UNKNOWN");
    }

    private CloudTranslationCreateApiRequest MapRequest(
        Guid requestId,
        LocalJob localJob,
        TranslationSceneRequest request) => new(
            requestId,
            project.ProjectId,
            localJob.JobId,
            ProviderId,
            ModelId,
            request.ProjectName,
            request.SourceLanguage,
            request.TargetLanguage,
            request.ProjectSummary,
            request.CharacterInstructions,
            request.StyleInstructions,
            request.ChapterContext,
            request.Pass.ToString(),
            request.Glossary.Select(item => new CloudTranslationGlossaryEntryApiRequest(
                item.SourceText,
                item.TargetText,
                item.Note)).ToArray(),
            request.TranslationMemory.Select(item => new CloudTranslationMemoryEntryApiRequest(
                item.SourceText,
                item.TranslatedText,
                item.UpdatedAtUtc)).ToArray(),
            request.Cues.Select(item => new CloudTranslationCueApiRequest(
                item.CueId,
                item.StartMilliseconds,
                item.EndMilliseconds,
                item.Speaker,
                item.OriginalText,
                item.IsTarget,
                item.SuggestedMaximumCharacters,
                item.CandidateTranslation)).ToArray());

    private async Task ApplyResponseAsync(
        CloudUsageSettlement settlement,
        CloudTranslationJobApiResponse response,
        CancellationToken cancellationToken)
    {
        await MutateSettlementAsync(() =>
        {
            settlement.TranslationJobId = response.TranslationJobId;
            settlement.ProviderCode = response.ProviderCode;
            settlement.ModelId = response.ModelId;
            settlement.UnitCode = "LLM_TOKEN";
            settlement.Status = response.Status;
            settlement.EstimatedInputUnits = response.EstimatedInputTokens;
            settlement.EstimatedOutputUnits = response.EstimatedOutputTokens;
            settlement.ActualInputUnits = Math.Max(0, response.ActualInputTokens ?? 0);
            settlement.ActualOutputUnits = Math.Max(0, response.ActualOutputTokens ?? 0);
            settlement.CachedInputUnits = Math.Max(0, response.CachedInputTokens ?? 0);
            settlement.ApiRequests = Math.Max(0, response.ApiRequests);
            settlement.RetryRequests = Math.Max(0, response.RetryRequests);
            settlement.UsageWasEstimated = response.UsageSource == "ESTIMATED";
            settlement.ErrorMessage = response.ErrorMessage;
            settlement.UpdatedAtUtc = DateTime.UtcNow;
        }, cancellationToken);
    }

    private async Task TryCancelAsync(CloudUsageSettlement settlement, Guid translationJobId)
    {
        try
        {
            var response = await cloudAccess.CancelTranslationAsync(
                translationJobId,
                CancellationToken.None);
            await ApplyResponseAsync(settlement, response, CancellationToken.None);
        }
        catch (Exception exception) when (exception is ApiClientException or HttpRequestException or TaskCanceledException)
        {
            await MutateSettlementAsync(() =>
            {
                settlement.ErrorMessage = exception.Message;
                settlement.UpdatedAtUtc = DateTime.UtcNow;
            }, CancellationToken.None);
        }
    }

    private Task MarkSubmissionFailureAsync(CloudUsageSettlement settlement, string message) =>
        MutateSettlementAsync(() =>
        {
            settlement.Status = "SUBMISSION_FAILED";
            settlement.ErrorMessage = message;
            settlement.UpdatedAtUtc = DateTime.UtcNow;
        }, CancellationToken.None);

    private Task MarkSubmissionUnknownAsync(CloudUsageSettlement settlement, string message) =>
        MutateSettlementAsync(() =>
        {
            settlement.Status = "SUBMISSION_UNKNOWN";
            settlement.ErrorMessage = message;
            settlement.UpdatedAtUtc = DateTime.UtcNow;
        }, CancellationToken.None);

    private async Task MutateSettlementAsync(Action mutation, CancellationToken cancellationToken)
    {
        await _settlementGate.WaitAsync(cancellationToken);
        try
        {
            mutation();
            await workspace.SaveAsync(project, cancellationToken);
        }
        finally
        {
            _settlementGate.Release();
        }
    }

    private static bool IsTerminal(string status) =>
        status is "SUCCEEDED" or "FAILED" or "UNKNOWN" or "CANCELLED";

    private static bool IsRetryableServerError(ApiClientException exception) =>
        exception.StatusCode >= 500
        || exception.Code is "SERVER_UNAVAILABLE" or "CLOUD_CONTROL_UNAVAILABLE";
}

public sealed class CloudUsageSettlementReconciler(
    IDesktopCloudAccessGateway cloudAccess,
    ProjectWorkspaceService workspace)
{
    public async Task ReconcileAsync(ProjectManifest project, CancellationToken cancellationToken)
    {
        var changed = false;
        foreach (var settlement in project.Jobs
            .SelectMany(job => job.CloudSettlements ?? [])
            .Where(item => item.Status is "SUBMITTING" or "SUBMISSION_UNKNOWN"
                or "QUEUED" or "PROCESSING" or "SETTLING"))
        {
            try
            {
                var response = settlement.TranslationJobId is Guid translationJobId
                    ? await cloudAccess.GetTranslationAsync(translationJobId, cancellationToken)
                    : await cloudAccess.GetTranslationByRequestAsync(
                        settlement.RequestId,
                        cancellationToken);
                settlement.TranslationJobId = response.TranslationJobId;
                settlement.Status = response.Status;
                settlement.EstimatedInputUnits = response.EstimatedInputTokens;
                settlement.EstimatedOutputUnits = response.EstimatedOutputTokens;
                settlement.ActualInputUnits = Math.Max(0, response.ActualInputTokens ?? 0);
                settlement.ActualOutputUnits = Math.Max(0, response.ActualOutputTokens ?? 0);
                settlement.CachedInputUnits = Math.Max(0, response.CachedInputTokens ?? 0);
                settlement.ApiRequests = Math.Max(0, response.ApiRequests);
                settlement.RetryRequests = Math.Max(0, response.RetryRequests);
                settlement.UsageWasEstimated = response.UsageSource == "ESTIMATED";
                settlement.ErrorMessage = response.ErrorMessage;
                settlement.UpdatedAtUtc = DateTime.UtcNow;
                changed = true;
            }
            catch (Exception exception) when (exception is ApiClientException or HttpRequestException or TaskCanceledException)
            {
                settlement.ErrorMessage = exception.Message;
                settlement.UpdatedAtUtc = DateTime.UtcNow;
                changed = true;
            }
        }

        if (changed)
        {
            await workspace.SaveAsync(project, CancellationToken.None);
        }
    }
}
