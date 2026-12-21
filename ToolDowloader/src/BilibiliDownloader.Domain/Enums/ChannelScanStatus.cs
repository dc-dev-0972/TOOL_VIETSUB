namespace BilibiliDownloader.Domain.Enums;

public enum ChannelScanStatus
{
    Created,
    ResolvingChannel,
    Scanning,
    Paused,
    Completed,
    Cancelled,
    Failed,
    Interrupted,
    CoolingDown
}
