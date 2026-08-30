namespace BilibiliDownloader.Domain.Enums;

public enum ChannelDownloadPlanStatus
{
    Created,
    Running,
    Completed,
    CompletedWithErrors,
    Cancelled,
    Interrupted
}
