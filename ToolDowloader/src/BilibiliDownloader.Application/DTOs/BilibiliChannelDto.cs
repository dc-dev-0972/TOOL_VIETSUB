namespace BilibiliDownloader.Application.DTOs;

public sealed record BilibiliChannelDto
{
    public required long ChannelId { get; init; }
    public required string CanonicalUrl { get; init; }
    public required string DisplayName { get; init; }
    public string AvatarUrl { get; init; } = string.Empty;
    public int ReportedVideoCount { get; init; }
}
