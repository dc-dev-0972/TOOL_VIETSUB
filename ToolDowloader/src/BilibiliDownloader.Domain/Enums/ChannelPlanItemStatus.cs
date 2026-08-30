namespace BilibiliDownloader.Domain.Enums;

public enum ChannelPlanItemStatus
{
    Queued,
    Resolving,
    Downloading,
    Merging,
    Completed,
    Failed,
    Cancelled,
    Interrupted,
    SkippedDuplicate
}
