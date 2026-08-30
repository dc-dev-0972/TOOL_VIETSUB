using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Domain.Entities;

public sealed class ChannelCatalogItem
{
    public Guid Id { get; set; }
    public Guid ChannelId { get; set; }
    public BilibiliChannel? Channel { get; set; }
    public string Bvid { get; set; } = string.Empty;
    public int PageNumber { get; set; } = 1;
    public string Title { get; set; } = string.Empty;
    public string PartTitle { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;
    public int DurationSeconds { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public bool IsMultipart { get; set; }
    public ChannelCatalogState CatalogState { get; set; } = ChannelCatalogState.Discovered;
    public Guid? LastDownloadJobId { get; set; }
    public string? CompletedOutputPath { get; set; }
    public DateTime LastSeenAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
