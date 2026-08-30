using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Application.DTOs;

public sealed record ChannelDownloadPlanRequestDto
{
    public Guid ChannelId { get; init; }
    public IReadOnlyList<Guid> CatalogItemIds { get; init; } = [];
    public VideoQuality RequestedQuality { get; init; } = VideoQuality.BestAvailable;
    public required string OutputDirectory { get; init; }
    public bool SkipCompleted { get; init; } = true;
}
