using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Application.DTOs;

public sealed record ChannelScanProgressDto
{
    public Guid SessionId { get; init; }
    public ChannelScanStatus Status { get; init; }
    public int PagesScanned { get; init; }
    public int TotalPages { get; init; }
    public int VideosDiscovered { get; init; }
    public int PartsDiscovered { get; init; }
    public int NewItems { get; init; }
    public TimeSpan? CooldownRemaining { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed record ChannelScanResultDto
{
    public Guid SessionId { get; init; }
    public Guid ChannelCatalogId { get; init; }
    public required BilibiliChannelDto Channel { get; init; }
    public int PagesScanned { get; init; }
    public int VideosDiscovered { get; init; }
    public int PartsDiscovered { get; init; }
    public int NewItems { get; init; }
}
