namespace BilibiliDownloader.Domain.Models;

public sealed record BilibiliChannelInput(
    long ChannelId,
    bool IsValid,
    string? CanonicalUrl = null,
    string? Error = null)
{
    public static BilibiliChannelInput Invalid(string error) => new(0, false, null, error);
}
