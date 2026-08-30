using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Domain.Entities;

public sealed class BilibiliChannel
{
    public Guid Id { get; set; }
    public long RemoteChannelId { get; set; }
    public string CanonicalUrl { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public int ReportedVideoCount { get; set; }
    public DateTime? LastScanStartedAtUtc { get; set; }
    public DateTime? LastScanCompletedAtUtc { get; set; }
    public ChannelScanStatus? LastScanStatus { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
