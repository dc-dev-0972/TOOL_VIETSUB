namespace BilibiliDownloader.Infrastructure.Configuration;

public sealed class ChannelScanOptions
{
    public const string SectionName = "ChannelScan";

    public int PageSize { get; set; } = 30;
    public int RequestDelayMilliseconds { get; set; } = 1_000;
    public int DetailRequestDelayMilliseconds { get; set; } = 500;
    public int MaximumPages { get; set; } = 10_000;
    public int MaximumItems { get; set; } = 100_000;
    public int DownloadPlanWindowSize { get; set; } = 20;
    public int MaximumRetries { get; set; } = 3;
    public int RetryBaseDelayMilliseconds { get; set; } = 1_000;
    public int RateLimitRetryBaseDelayMilliseconds { get; set; } = 15_000;
    public int RateLimitCooldownFirstMinutes { get; set; } = 5;
    public int RateLimitCooldownSecondMinutes { get; set; } = 15;
    public int RateLimitCooldownMaximumMinutes { get; set; } = 30;
}
