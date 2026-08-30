namespace BilibiliDownloader.Application.DTOs;

public sealed record BilibiliChannelVideoDto
{
    public required string Bvid { get; init; }
    public required string Title { get; init; }
    public string Author { get; init; } = string.Empty;
    public string ThumbnailUrl { get; init; } = string.Empty;
    public int DurationSeconds { get; init; }
    public DateTime? PublishedAtUtc { get; init; }
    public bool IsMultipart { get; init; }
}

public sealed record BilibiliVideoPartDto
{
    public int PageNumber { get; init; }
    public required string PartTitle { get; init; }
    public int DurationSeconds { get; init; }
}

public sealed record BilibiliChannelPageDto
{
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalItems { get; init; }
    public IReadOnlyList<BilibiliChannelVideoDto> Items { get; init; } = [];
}
