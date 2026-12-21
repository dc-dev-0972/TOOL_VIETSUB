using System.Net;
using System.Text.Json;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BilibiliDownloader.Infrastructure.Bilibili;

public sealed class BilibiliPublicSessionState
{
    internal SemaphoreSlim Gate { get; } = new(1, 1);
    internal string? Cookie { get; set; }
    internal DateTime ExpiresAtUtc { get; set; }

    public void Invalidate()
    {
        Cookie = null;
        ExpiresAtUtc = default;
    }
}

public sealed class BilibiliClient(
    HttpClient httpClient,
    IOptions<BilibiliOptions> options,
    ILogger<BilibiliClient> logger,
    BilibiliPublicSessionState? publicSessionState = null,
    IBilibiliRateLimitCoordinator? rateLimitCoordinator = null)
{
    private readonly BilibiliPublicSessionState _publicSessionState =
        publicSessionState ?? new BilibiliPublicSessionState();
    private readonly IBilibiliRateLimitCoordinator? _rateLimitCoordinator = rateLimitCoordinator;

    public Task<JsonDocument> GetVideoViewAsync(string bvid, CancellationToken cancellationToken) =>
        GetJsonAsync($"x/web-interface/view?bvid={Uri.EscapeDataString(bvid)}", cancellationToken);

    public Task<JsonDocument> GetPlayUrlAsync(string bvid, long cid, CancellationToken cancellationToken) =>
        GetJsonAsync(
            $"x/player/playurl?bvid={Uri.EscapeDataString(bvid)}&cid={cid}&qn=127&fnval=4048&fourk=1",
            cancellationToken);

    public async Task<JsonDocument> GetNavigationAsync(CancellationToken cancellationToken)
    {
        var cookie = await GetPublicSessionCookieAsync(cancellationToken).ConfigureAwait(false);
        return await GetJsonAsync(
            "x/web-interface/nav",
            cancellationToken,
            cookie: cookie).ConfigureAwait(false);
    }

    public async Task<JsonDocument> GetChannelCardAsync(long channelId, CancellationToken cancellationToken)
    {
        var cookie = await GetPublicSessionCookieAsync(cancellationToken).ConfigureAwait(false);
        return await GetJsonAsync(
            $"x/web-interface/card?mid={channelId.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            cancellationToken,
            new Uri($"https://space.bilibili.com/{channelId}/video"),
            cookie).ConfigureAwait(false);
    }

    public async Task<JsonDocument> GetChannelVideosAsync(
        long channelId,
        string signedQuery,
        CancellationToken cancellationToken)
    {
        var cookie = await GetPublicSessionCookieAsync(cancellationToken).ConfigureAwait(false);
        return await GetJsonAsync(
            $"x/space/wbi/arc/search?{signedQuery}",
            cancellationToken,
            new Uri($"https://space.bilibili.com/{channelId}/video"),
            cookie).ConfigureAwait(false);
    }

    public void InvalidatePublicSession()
    {
        _publicSessionState.Invalidate();
    }

    private async Task<JsonDocument> GetJsonAsync(
        string relativeUri,
        CancellationToken cancellationToken,
        Uri? referrer = null,
        string? cookie = null)
    {
        try
        {
            if (_rateLimitCoordinator is not null)
            {
                await _rateLimitCoordinator
                    .WaitIfNeededAsync(cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, relativeUri);
            if (referrer is not null)
            {
                request.Headers.Referrer = referrer;
            }

            if (!string.IsNullOrWhiteSpace(cookie))
            {
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            }

            using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.PreconditionFailed)
            {
                if (_rateLimitCoordinator is not null)
                {
                    await _rateLimitCoordinator
                        .RegisterRateLimitAsync(CancellationToken.None)
                        .ConfigureAwait(false);
                }

                throw new AppException(
                    AppErrorCode.RateLimited,
                    "Bilibili đang giới hạn request. Hãy chờ rồi thử lại.");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new AppException(AppErrorCode.VideoNotFound, "Không tìm thấy video Bilibili.");
            }

            response.EnsureSuccessStatusCode();
            var maximumBytes = options.Value.MaximumResponseBytes;
            if (response.Content.Headers.ContentLength is > 0 &&
                response.Content.Headers.ContentLength > maximumBytes)
            {
                throw new AppException(AppErrorCode.VideoNotAvailable, "Phản hồi từ Bilibili vượt quá giới hạn an toàn.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var limited = new LimitedReadStream(stream, maximumBytes);
            var document = await JsonDocument.ParseAsync(limited, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_rateLimitCoordinator is not null)
            {
                await _rateLimitCoordinator
                    .RegisterSuccessAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }

            return document;
        }
        catch (AppException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AppException(AppErrorCode.Timeout, "Bilibili không phản hồi trong thời gian cho phép.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Bilibili request failed for {RelativeUri}", relativeUri.Split('?')[0]);
            throw new AppException(AppErrorCode.NetworkError, "Không thể kết nối tới Bilibili.", exception);
        }
        catch (JsonException exception)
        {
            throw new AppException(AppErrorCode.VideoNotAvailable, "Bilibili trả về dữ liệu không hợp lệ.", exception);
        }
    }

    private async Task<string> GetPublicSessionCookieAsync(CancellationToken cancellationToken)
    {
        if (_publicSessionState.Cookie is not null && DateTime.UtcNow < _publicSessionState.ExpiresAtUtc)
        {
            return _publicSessionState.Cookie;
        }

        await _publicSessionState.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_publicSessionState.Cookie is not null && DateTime.UtcNow < _publicSessionState.ExpiresAtUtc)
            {
                return _publicSessionState.Cookie;
            }

            using var document = await GetJsonAsync(
                "x/frontend/finger/spi",
                cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            var code = root.TryGetProperty("code", out var codeElement) &&
                       codeElement.TryGetInt32(out var result)
                ? result
                : -1;
            if (code != 0 ||
                !root.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("b_3", out var buvid3Element) ||
                !data.TryGetProperty("b_4", out var buvid4Element))
            {
                throw new AppException(
                    AppErrorCode.ChannelNotAvailable,
                    "Bilibili không cung cấp phiên công khai để quét kênh.");
            }

            var buvid3 = buvid3Element.GetString();
            var buvid4 = buvid4Element.GetString();
            if (!IsSafeCookieValue(buvid3) || !IsSafeCookieValue(buvid4))
            {
                throw new AppException(
                    AppErrorCode.ChannelNotAvailable,
                    "Phiên công khai do Bilibili trả về không hợp lệ.");
            }

            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
            _publicSessionState.Cookie = $"buvid3={buvid3}; buvid4={buvid4}; b_nut={timestamp}";
            _publicSessionState.ExpiresAtUtc = DateTime.UtcNow.AddHours(6);
            return _publicSessionState.Cookie;
        }
        finally
        {
            _publicSessionState.Gate.Release();
        }
    }

    private static bool IsSafeCookieValue(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 256 &&
        value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or '+' or '/' or '=');

}

internal sealed class LimitedReadStream(Stream inner, long maximumBytes) : Stream
{
    private long _totalRead;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _totalRead; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = inner.Read(buffer, offset, count);
        Track(read);
        return read;
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Track(read);
        return read;
    }

    private void Track(int read)
    {
        _totalRead += read;
        if (_totalRead > maximumBytes)
        {
            throw new IOException("Response exceeded the configured size limit.");
        }
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}
