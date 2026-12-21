using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Models;

namespace BilibiliDownloader.Infrastructure.Bilibili;

public sealed class BilibiliChannelUrlParser : IBilibiliChannelUrlParser
{
    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "space.bilibili.com",
        "www.bilibili.com",
        "bilibili.com"
    };

    public BilibiliChannelInput Parse(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return BilibiliChannelInput.Invalid("Vui lòng nhập URL kênh hoặc UID Bilibili.");
        }

        // Users commonly paste a URL copied from a chat message with a
        // surrounding quote. Remove only boundary quotes; never alter the
        // URL's interior so validation remains strict.
        var value = input.Trim().Trim('"', '\'').Trim();
        if (TryParseChannelId(value, out var directId))
        {
            return Valid(directId);
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return BilibiliChannelInput.Invalid("URL kênh Bilibili phải là HTTPS hoặc nhập UID dạng số.");
        }

        if (!AllowedHosts.Contains(uri.IdnHost) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            return BilibiliChannelInput.Invalid("Tên miền kênh Bilibili không được hỗ trợ.");
        }

        var segments = uri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? idSegment = null;
        if (string.Equals(uri.IdnHost, "space.bilibili.com", StringComparison.OrdinalIgnoreCase) &&
            segments.Length >= 1)
        {
            idSegment = segments[0];
        }
        else if (segments.Length >= 2 &&
                 string.Equals(segments[0], "space", StringComparison.OrdinalIgnoreCase))
        {
            idSegment = segments[1];
        }

        return TryParseChannelId(idSegment, out var channelId)
            ? Valid(channelId)
            : BilibiliChannelInput.Invalid("URL kênh phải chứa UID Bilibili hợp lệ.");
    }

    private static bool TryParseChannelId(string? value, out long channelId) =>
        long.TryParse(value, out channelId) && channelId > 0;

    private static BilibiliChannelInput Valid(long channelId) => new(
        channelId,
        true,
        $"https://space.bilibili.com/{channelId}/video");
}
