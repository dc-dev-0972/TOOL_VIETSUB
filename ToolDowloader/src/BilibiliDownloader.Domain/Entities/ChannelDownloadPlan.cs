using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Domain.Entities;

public sealed class ChannelDownloadPlan
{
    public Guid Id { get; set; }
    public Guid ChannelId { get; set; }
    public BilibiliChannel? Channel { get; set; }
    public ChannelDownloadPlanStatus Status { get; set; }
    public VideoQuality RequestedQuality { get; set; }
    public string OutputDirectory { get; set; } = string.Empty;
    public bool SkipCompleted { get; set; } = true;
    public int TotalItems { get; set; }
    public int CompletedItems { get; set; }
    public int FailedItems { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
