namespace BilibiliDownloader.Application.DTOs;

public sealed record ChannelScanPolicy(
    int PageSize = 30,
    int RequestDelayMilliseconds = 1_000,
    int DetailRequestDelayMilliseconds = 500,
    int MaximumPages = 10_000,
    int MaximumItems = 100_000,
    int DownloadPlanWindowSize = 20,
    int MaximumRetries = 3,
    int RetryBaseDelayMilliseconds = 1_000,
    int RateLimitRetryBaseDelayMilliseconds = 15_000);
