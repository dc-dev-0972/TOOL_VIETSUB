using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Domain.Entities;

public sealed class ChannelScanSession
{
    public Guid Id { get; set; }
    public Guid ChannelId { get; set; }
    public BilibiliChannel? Channel { get; set; }
    public ChannelScanMode Mode { get; set; }
    public ChannelScanStatus Status { get; set; }
    public int NextPageNumber { get; set; } = 1;
    public int PagesScanned { get; set; }
    public int VideosDiscovered { get; set; }
    public int PartsDiscovered { get; set; }
    public int NewItems { get; set; }
    public int DuplicateItems { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}
