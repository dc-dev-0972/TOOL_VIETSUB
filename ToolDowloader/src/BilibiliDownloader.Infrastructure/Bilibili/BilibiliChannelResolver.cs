using System.Globalization;
using System.Text.Json;
using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Domain.Models;

namespace BilibiliDownloader.Infrastructure.Bilibili;

public sealed class BilibiliChannelResolver(
    BilibiliClient client,
    IWbiSignatureService signatureService) : IBilibiliChannelResolver
{
    public async Task<BilibiliChannelDto> ResolveChannelAsync(
        BilibiliChannelInput input,
        CancellationToken cancellationToken)
    {
        if (!input.IsValid || input.ChannelId <= 0)
        {
            throw new AppException(AppErrorCode.InvalidChannel, input.Error ?? "UID kênh không hợp lệ.");
        }

        using var document = await client
            .GetChannelCardAsync(input.ChannelId, cancellationToken)
            .ConfigureAwait(false);
        var data = GetSuccessfulData(document.RootElement, "Không thể lấy thông tin kênh Bilibili.");
        if (!data.TryGetProperty("card", out var card))
        {
            throw new AppException(AppErrorCode.ChannelNotFound, "Không tìm thấy kênh Bilibili.");
        }

        var remoteId = GetInt64(card, "mid");
        if (remoteId <= 0)
        {
            remoteId = input.ChannelId;
        }

        return new BilibiliChannelDto
        {
            ChannelId = remoteId,
            CanonicalUrl = $"https://space.bilibili.com/{remoteId}/video",
            DisplayName = GetString(card, "name", remoteId.ToString(CultureInfo.InvariantCulture)),
            AvatarUrl = NormalizeHttps(GetString(card, "face", string.Empty)),
            ReportedVideoCount = GetInt(data, "archive_count")
        };
    }

    public async Task<BilibiliChannelPageDto> GetVideosPageAsync(
        long channelId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 50);
        var query = await signatureService.SignAsync(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["mid"] = channelId.ToString(CultureInfo.InvariantCulture),
                ["order"] = "pubdate",
                ["platform"] = "web",
                ["pn"] = pageNumber.ToString(CultureInfo.InvariantCulture),
                ["ps"] = pageSize.ToString(CultureInfo.InvariantCulture),
                ["web_location"] = "1550101"
            },
            cancellationToken).ConfigureAwait(false);
        using var document = await client
            .GetChannelVideosAsync(channelId, query, cancellationToken)
            .ConfigureAwait(false);
        var data = GetSuccessfulData(document.RootElement, "Không thể lấy danh sách video của kênh.");
        var totalItems = data.TryGetProperty("page", out var page)
            ? GetInt(page, "count")
            : 0;
        if (!data.TryGetProperty("list", out var list) ||
            !list.TryGetProperty("vlist", out var videos) ||
            videos.ValueKind != JsonValueKind.Array)
        {
            return new BilibiliChannelPageDto
            {
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalItems = totalItems
            };
        }

        var items = videos.EnumerateArray()
            .Select(video => new BilibiliChannelVideoDto
            {
                Bvid = GetString(video, "bvid", string.Empty),
                Title = GetString(video, "title", "Video Bilibili"),
                Author = GetString(video, "author", string.Empty),
                ThumbnailUrl = NormalizeHttps(GetString(video, "pic", string.Empty)),
                DurationSeconds = ParseDuration(GetString(video, "length", string.Empty)),
                PublishedAtUtc = ParseUnixTime(GetInt64(video, "created")),
                IsMultipart = GetInt(video, "is_union_video") == 1
            })
            .Where(video => video.Bvid.StartsWith("BV", StringComparison.Ordinal) && video.Bvid.Length == 12)
            .ToArray();
        return new BilibiliChannelPageDto
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalItems = Math.Max(totalItems, items.Length),
            Items = items
        };
    }

    public async Task<IReadOnlyList<BilibiliVideoPartDto>> GetVideoPartsAsync(
        string bvid,
        CancellationToken cancellationToken)
    {
        using var document = await client.GetVideoViewAsync(bvid, cancellationToken).ConfigureAwait(false);
        var data = GetSuccessfulData(document.RootElement, "Không thể lấy danh sách phần của video.");
        if (!data.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return pages.EnumerateArray()
            .Select((part, index) => new BilibiliVideoPartDto
            {
                PageNumber = Math.Max(1, GetInt(part, "page") is var value && value > 0 ? value : index + 1),
                PartTitle = GetString(part, "part", $"Phần {index + 1}"),
                DurationSeconds = GetInt(part, "duration")
            })
            .ToArray();
    }

    private JsonElement GetSuccessfulData(JsonElement root, string fallbackMessage)
    {
        var code = root.TryGetProperty("code", out var codeElement) && codeElement.TryGetInt32(out var value)
            ? value
            : -1;
        if (code == 0 && root.TryGetProperty("data", out var data) && data.ValueKind != JsonValueKind.Null)
        {
            return data;
        }

        var message = root.TryGetProperty("message", out var messageElement)
            ? messageElement.GetString()
            : fallbackMessage;
        var errorCode = code switch
        {
            -404 => AppErrorCode.ChannelNotFound,
            -412 or -352 => AppErrorCode.RateLimited,
            _ => AppErrorCode.ChannelNotAvailable
        };
        var publicMessage = errorCode == AppErrorCode.RateLimited
            ? "Bilibili đang giới hạn request quét kênh. Hãy chờ rồi thử lại."
            : string.IsNullOrWhiteSpace(message) ? fallbackMessage : message;
        if (code is -412 or -352)
        {
            client.InvalidatePublicSession();
        }

        throw new AppException(errorCode, publicMessage);
    }

    private static int GetInt(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.TryGetInt32(out var result) ? result : 0;

    private static long GetInt64(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var result))
        {
            return result;
        }

        return value.ValueKind == JsonValueKind.String &&
               long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out result)
            ? result
            : 0;
    }

    private static string GetString(JsonElement element, string propertyName, string fallback) =>
        element.TryGetProperty(propertyName, out var value) ? value.GetString() ?? fallback : fallback;

    private static string NormalizeHttps(string url) => url.StartsWith("//", StringComparison.Ordinal)
        ? $"https:{url}"
        : url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? $"https://{url[7..]}" : url;

    private static int ParseDuration(string value)
    {
        var parts = value.Split(':');
        if (parts.Length is < 2 or > 3 || parts.Any(part => !int.TryParse(part, out _)))
        {
            return 0;
        }

        var numbers = parts.Select(int.Parse).ToArray();
        return numbers.Length == 2
            ? checked((numbers[0] * 60) + numbers[1])
            : checked((numbers[0] * 3600) + (numbers[1] * 60) + numbers[2]);
    }

    private static DateTime? ParseUnixTime(long seconds)
    {
        try
        {
            return seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime : null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
