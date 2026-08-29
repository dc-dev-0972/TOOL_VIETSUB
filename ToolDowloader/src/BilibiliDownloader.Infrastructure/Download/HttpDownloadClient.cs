using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Infrastructure.Bilibili;
using BilibiliDownloader.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BilibiliDownloader.Infrastructure.Download;

public sealed record TransferProgress(long DownloadedBytes, long? TotalBytes, double SpeedBytesPerSecond);

public interface IHttpDownloadClient
{
    Task<long> DownloadFileAsync(
        IReadOnlyList<string> urls,
        string destinationPath,
        long maximumFileSize,
        int maximumRetries,
        TimeSpan inactivityTimeout,
        IProgress<TransferProgress> progress,
        CancellationToken cancellationToken);
}

public sealed class HttpDownloadClient(
    HttpClient httpClient,
    IRemoteUriValidator uriValidator,
    IOptions<DownloadOptions> options,
    ILogger<HttpDownloadClient> logger) : IHttpDownloadClient, IDisposable
{
    private const int MaximumRedirects = 3;

    public Task<long> DownloadFileAsync(
        string url,
        string destinationPath,
        long maximumFileSize,
        int maximumRetries,
        TimeSpan inactivityTimeout,
        IProgress<TransferProgress> progress,
        CancellationToken cancellationToken) => DownloadFileAsync(
            [url],
            destinationPath,
            maximumFileSize,
            maximumRetries,
            inactivityTimeout,
            progress,
            cancellationToken);

    public async Task<long> DownloadFileAsync(
        IReadOnlyList<string> urls,
        string destinationPath,
        long maximumFileSize,
        int maximumRetries,
        TimeSpan inactivityTimeout,
        IProgress<TransferProgress> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(urls);
        if (urls.Count == 0 || urls.All(string.IsNullOrWhiteSpace))
        {
            throw new AppException(AppErrorCode.VideoNotAvailable, "Không có media URL hợp lệ để tải xuống.");
        }

        var candidates = urls
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Exception? lastException = null;
        for (var round = 0; round <= maximumRetries; round++)
        {
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    return await DownloadAttemptAsync(
                        candidate,
                        destinationPath,
                        maximumFileSize,
                        inactivityTimeout,
                        progress,
                        allowSegments: true,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (IsRetryable(exception, cancellationToken))
                {
                    lastException = exception;
                    logger.LogWarning(
                        "Media download from candidate {CandidateIndex}/{CandidateCount} failed with {FailureType}",
                        Array.IndexOf(candidates, candidate) + 1,
                        candidates.Length,
                        exception.GetType().Name);
                }
            }

            if (lastException is AppException { Code: AppErrorCode.VideoNotAvailable })
            {
                break;
            }

            if (round < maximumRetries)
            {
                var delay = TimeSpan.FromMilliseconds(
                    Math.Min(10_000, 500 * Math.Pow(2, round)) + Random.Shared.Next(0, 250));
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }

        if (lastException is AppException appException)
        {
            throw appException;
        }

        throw new AppException(AppErrorCode.NetworkError, "Kết nối tới máy chủ media bị gián đoạn.", lastException);
    }

    private async Task<long> DownloadAttemptAsync(
        string url,
        string destinationPath,
        long maximumFileSize,
        TimeSpan inactivityTimeout,
        IProgress<TransferProgress> progress,
        bool allowSegments,
        CancellationToken cancellationToken)
    {
        var source = await uriValidator.ValidateMediaAsync(url, cancellationToken).ConfigureAwait(false);
        var fullDestination = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullDestination)!);
        var existingBytes = File.Exists(fullDestination) ? new FileInfo(fullDestination).Length : 0;
        var resumeMetadata = await ReadResumeMetadataAsync(fullDestination, cancellationToken).ConfigureAwait(false);
        if (existingBytes > maximumFileSize)
        {
            throw new AppException(AppErrorCode.FileTooLarge, "Phần video đã tải vượt quá giới hạn kích thước.");
        }

        HttpResponseMessage? response = null;
        try
        {
            var sent = await SendWithRedirectsAsync(
                source,
                uri =>
                {
                    var request = CreateMediaRequest(uri);
                    if (existingBytes > 0)
                    {
                        request.Headers.Range = new RangeHeaderValue(existingBytes, null);
                        ApplyIfRange(request, resumeMetadata);
                    }

                    return request;
                },
                cancellationToken).ConfigureAwait(false);
            response = sent.Response;

            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existingBytes > 0)
            {
                var knownLength = response.Content.Headers.ContentRange?.Length;
                if (knownLength == existingBytes)
                {
                    progress.Report(new TransferProgress(existingBytes, existingBytes, 0));
                    return existingBytes;
                }

                File.Delete(fullDestination);
                throw new IOException("The remote media changed while resuming.");
            }

            ThrowForMediaStatus(response);
            var append = existingBytes > 0 && response.StatusCode == HttpStatusCode.PartialContent;
            if (append)
            {
                var range = response.Content.Headers.ContentRange;
                if (range?.From != existingBytes)
                {
                    throw new IOException("The media server returned an invalid resume range.");
                }
            }
            else if (existingBytes > 0)
            {
                existingBytes = 0;
            }

            var responseBytes = response.Content.Headers.ContentLength;
            var totalBytes = response.Content.Headers.ContentRange?.Length ??
                (responseBytes is null ? null : existingBytes + responseBytes.Value);
            if (totalBytes > maximumFileSize)
            {
                throw new AppException(AppErrorCode.FileTooLarge, "Video vượt quá giới hạn kích thước đã cấu hình.");
            }

            var responseMetadata = CreateResumeMetadata(response, totalBytes);
            if (resumeMetadata is not null && !resumeMetadata.IsCompatibleWith(responseMetadata))
            {
                DeleteSegmentFiles(fullDestination);
                DeleteResumeMetadata(fullDestination);
                if (append)
                {
                    if (File.Exists(fullDestination))
                    {
                        File.Delete(fullDestination);
                    }

                    throw new IOException("The remote media changed while resuming.");
                }
            }

            await WriteResumeMetadataAsync(fullDestination, responseMetadata, cancellationToken).ConfigureAwait(false);

            if (allowSegments && existingBytes == 0 &&
                totalBytes is > 0 &&
                totalBytes >= options.Value.SegmentThresholdBytes &&
                options.Value.ParallelSegmentCount > 1 &&
                response.Headers.AcceptRanges.Contains("bytes", StringComparer.OrdinalIgnoreCase))
            {
                response.Dispose();
                response = null;
                try
                {
                    var segmentedBytes = await DownloadSegmentedAsync(
                        sent.FinalUri,
                        fullDestination,
                        totalBytes.Value,
                        maximumFileSize,
                        inactivityTimeout,
                        progress,
                        cancellationToken).ConfigureAwait(false);
                    DeleteResumeMetadata(fullDestination);
                    return segmentedBytes;
                }
                catch (RangeNotSupportedException)
                {
                    DeleteSegmentFiles(fullDestination);
                    return await DownloadAttemptAsync(
                        sent.FinalUri.AbsoluteUri,
                        fullDestination,
                        maximumFileSize,
                        inactivityTimeout,
                        progress,
                        allowSegments: false,
                        cancellationToken).ConfigureAwait(false);
                }
            }

            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(
                fullDestination,
                append ? FileMode.Append : FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                options.Value.BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var downloaded = await CopyResponseAsync(
                input,
                output,
                existingBytes,
                totalBytes,
                maximumFileSize,
                inactivityTimeout,
                progress,
                cancellationToken).ConfigureAwait(false);
            if (totalBytes is not null && downloaded != totalBytes.Value)
            {
                throw new IOException(
                    $"Media response ended early ({downloaded} of {totalBytes.Value} bytes).");
            }

            DeleteResumeMetadata(fullDestination);
            return downloaded;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AppException(AppErrorCode.Timeout, "Download không nhận được dữ liệu trong thời gian cho phép.");
        }
        finally
        {
            response?.Dispose();
        }
    }

    private async Task<long> DownloadSegmentedAsync(
        Uri source,
        string destinationPath,
        long totalBytes,
        long maximumFileSize,
        TimeSpan inactivityTimeout,
        IProgress<TransferProgress> progress,
        CancellationToken cancellationToken)
    {
        if (totalBytes > maximumFileSize)
        {
            throw new AppException(AppErrorCode.FileTooLarge, "Video vượt quá giới hạn kích thước đã cấu hình.");
        }

        var segmentCount = Math.Clamp(options.Value.ParallelSegmentCount, 2, 8);
        var segmentSize = (long)Math.Ceiling(totalBytes / (double)segmentCount);
        long completedBytes = 0;
        for (var index = 0; index < segmentCount; index++)
        {
            var start = index * segmentSize;
            if (start >= totalBytes)
            {
                segmentCount = index;
                break;
            }

            var end = Math.Min(totalBytes - 1, start + segmentSize - 1);
            var path = SegmentPath(destinationPath, index);
            if (File.Exists(path))
            {
                var length = new FileInfo(path).Length;
                var expected = end - start + 1;
                if (length > expected)
                {
                    File.Delete(path);
                }
                else
                {
                    completedBytes += length;
                }
            }
        }

        var stopwatch = Stopwatch.StartNew();
        var progressGate = new object();
        var lastProgressReport = TimeSpan.Zero;
        var tasks = Enumerable.Range(0, segmentCount).Select(index =>
        {
            var start = index * segmentSize;
            var end = Math.Min(totalBytes - 1, start + segmentSize - 1);
            return DownloadSegmentAsync(
                source,
                SegmentPath(destinationPath, index),
                start,
                end,
                totalBytes,
                inactivityTimeout,
                bytes =>
                {
                    var aggregate = Interlocked.Add(ref completedBytes, bytes);
                    lock (progressGate)
                    {
                        if (stopwatch.Elapsed - lastProgressReport <
                            TimeSpan.FromMilliseconds(options.Value.ProgressIntervalMilliseconds))
                        {
                            return;
                        }

                        progress.Report(new TransferProgress(
                            aggregate,
                            totalBytes,
                            aggregate / Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001)));
                        lastProgressReport = stopwatch.Elapsed;
                    }
                },
                cancellationToken);
        }).ToArray();
        await Task.WhenAll(tasks).ConfigureAwait(false);

        await using (var destination = new FileStream(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            options.Value.BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            for (var index = 0; index < segmentCount; index++)
            {
                await using var segment = new FileStream(
                    SegmentPath(destinationPath, index),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    options.Value.BufferSize,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                await segment.CopyToAsync(destination, options.Value.BufferSize, cancellationToken).ConfigureAwait(false);
            }

            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        var finalLength = new FileInfo(destinationPath).Length;
        if (finalLength != totalBytes)
        {
            throw new IOException($"Segmented media length mismatch ({finalLength} of {totalBytes} bytes).");
        }

        DeleteSegmentFiles(destinationPath);
        progress.Report(new TransferProgress(
            finalLength,
            totalBytes,
            finalLength / Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001)));
        return finalLength;
    }

    private async Task DownloadSegmentAsync(
        Uri source,
        string segmentPath,
        long segmentStart,
        long segmentEnd,
        long totalBytes,
        TimeSpan inactivityTimeout,
        Action<int> reportBytes,
        CancellationToken cancellationToken)
    {
        var expectedLength = segmentEnd - segmentStart + 1;
        var existing = File.Exists(segmentPath) ? new FileInfo(segmentPath).Length : 0;
        if (existing == expectedLength)
        {
            return;
        }

        var requestedStart = segmentStart + existing;
        HttpResponseMessage? response = null;
        try
        {
            var sent = await SendWithRedirectsAsync(
                source,
                uri =>
                {
                    var request = CreateMediaRequest(uri);
                    request.Headers.Range = new RangeHeaderValue(requestedStart, segmentEnd);
                    return request;
                },
                cancellationToken).ConfigureAwait(false);
            response = sent.Response;
            if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                throw new RangeNotSupportedException();
            }

            var range = response.Content.Headers.ContentRange;
            if (range?.From != requestedStart || range.To != segmentEnd || range.Length != totalBytes)
            {
                throw new IOException("The media server returned an invalid segment range.");
            }

            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(
                segmentPath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.None,
                options.Value.BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var buffer = ArrayPool<byte>.Shared.Rent(options.Value.BufferSize);
            try
            {
                while (true)
                {
                    using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    readTimeout.CancelAfter(inactivityTimeout);
                    var read = await input.ReadAsync(
                        buffer.AsMemory(0, buffer.Length),
                        readTimeout.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    reportBytes(read);
                }

                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            var actualLength = new FileInfo(segmentPath).Length;
            if (actualLength != expectedLength)
            {
                throw new IOException(
                    $"Media segment ended early ({actualLength} of {expectedLength} bytes).");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AppException(AppErrorCode.Timeout, "Download không nhận được dữ liệu trong thời gian cho phép.");
        }
        finally
        {
            response?.Dispose();
        }
    }

    private async Task<long> CopyResponseAsync(
        Stream input,
        Stream output,
        long existingBytes,
        long? totalBytes,
        long maximumFileSize,
        TimeSpan inactivityTimeout,
        IProgress<TransferProgress> progress,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(options.Value.BufferSize);
        try
        {
            var downloaded = existingBytes;
            var stopwatch = Stopwatch.StartNew();
            var lastReport = TimeSpan.Zero;
            while (true)
            {
                using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                readTimeout.CancelAfter(inactivityTimeout);
                var read = await input.ReadAsync(
                    buffer.AsMemory(0, buffer.Length),
                    readTimeout.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                downloaded += read;
                if (downloaded > maximumFileSize)
                {
                    throw new AppException(AppErrorCode.FileTooLarge, "Video vượt quá giới hạn kích thước đã cấu hình.");
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                if (stopwatch.Elapsed - lastReport >=
                    TimeSpan.FromMilliseconds(options.Value.ProgressIntervalMilliseconds))
                {
                    var transferredThisAttempt = downloaded - existingBytes;
                    progress.Report(new TransferProgress(
                        downloaded,
                        totalBytes,
                        transferredThisAttempt / Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001)));
                    lastReport = stopwatch.Elapsed;
                }
            }

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            var attemptBytes = downloaded - existingBytes;
            progress.Report(new TransferProgress(
                downloaded,
                totalBytes ?? downloaded,
                attemptBytes / Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001)));
            return downloaded;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<(HttpResponseMessage Response, Uri FinalUri)> SendWithRedirectsAsync(
        Uri source,
        Func<Uri, HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken)
    {
        var current = source;
        for (var redirect = 0; redirect <= MaximumRedirects; redirect++)
        {
            using var headerTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            headerTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var request = requestFactory(current);
            var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                headerTimeout.Token).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is not null)
            {
                if (redirect == MaximumRedirects)
                {
                    response.Dispose();
                    throw new AppException(AppErrorCode.NetworkError, "Media chuyển hướng quá nhiều lần.");
                }

                var next = response.Headers.Location.IsAbsoluteUri
                    ? response.Headers.Location
                    : new Uri(current, response.Headers.Location);
                response.Dispose();
                current = await uriValidator.ValidateMediaAsync(next.AbsoluteUri, cancellationToken).ConfigureAwait(false);
                continue;
            }

            return (response, current);
        }

        throw new AppException(AppErrorCode.NetworkError, "Media chuyển hướng quá nhiều lần.");
    }

    private static HttpRequestMessage CreateMediaRequest(Uri uri)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Referrer = new Uri("https://www.bilibili.com/");
        return request;
    }

    private static void ThrowForMediaStatus(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
            (int)response.StatusCode >= 500)
        {
            throw new HttpRequestException("Transient media server error.", null, response.StatusCode);
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or
            HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            throw new AppException(
                AppErrorCode.VideoNotAvailable,
                $"Media URL không còn khả dụng (HTTP {(int)response.StatusCode}).");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new AppException(
                AppErrorCode.VideoNotAvailable,
                $"Máy chủ media từ chối request (HTTP {(int)response.StatusCode}).");
        }
    }

    private static bool IsRetryable(Exception exception, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        return exception switch
        {
            IOException => true,
            HttpRequestException { StatusCode: null } => true,
            HttpRequestException { StatusCode: HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests } => true,
            HttpRequestException httpException when (int?)httpException.StatusCode >= 500 => true,
            AppException { Code: AppErrorCode.Timeout or AppErrorCode.NetworkError or AppErrorCode.VideoNotAvailable } => true,
            _ => false
        };
    }

    private static string SegmentPath(string destinationPath, int index) =>
        $"{destinationPath}.segment-{index}.part";

    private static void DeleteSegmentFiles(string destinationPath)
    {
        var directory = Path.GetDirectoryName(destinationPath);
        var fileName = Path.GetFileName(destinationPath);
        if (directory is null || !Directory.Exists(directory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(directory, $"{fileName}.segment-*.part"))
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // A later retry can reuse or replace the remaining segment.
            }
        }
    }

    private static ResumeMetadata CreateResumeMetadata(HttpResponseMessage response, long? totalBytes) => new(
        totalBytes,
        response.Headers.ETag?.ToString(),
        response.Content.Headers.LastModified?.ToString("O"));

    private static void ApplyIfRange(HttpRequestMessage request, ResumeMetadata? metadata)
    {
        if (metadata?.ETag is not null && EntityTagHeaderValue.TryParse(metadata.ETag, out var entityTag))
        {
            request.Headers.IfRange = new RangeConditionHeaderValue(entityTag);
        }
        else if (metadata?.LastModified is not null &&
                 DateTimeOffset.TryParse(metadata.LastModified, out var lastModified))
        {
            request.Headers.IfRange = new RangeConditionHeaderValue(lastModified);
        }
    }

    private static async Task<ResumeMetadata?> ReadResumeMetadataAsync(
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var path = ResumeMetadataPath(destinationPath);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using var input = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync<ResumeMetadata>(
                input,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            DeleteResumeMetadata(destinationPath);
            return null;
        }
    }

    private static async Task WriteResumeMetadataAsync(
        string destinationPath,
        ResumeMetadata metadata,
        CancellationToken cancellationToken)
    {
        await using var output = new FileStream(
            ResumeMetadataPath(destinationPath),
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await JsonSerializer.SerializeAsync(output, metadata, cancellationToken: cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string ResumeMetadataPath(string destinationPath) => $"{destinationPath}.resume.json";

    private static void DeleteResumeMetadata(string destinationPath)
    {
        try
        {
            var path = ResumeMetadataPath(destinationPath);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // The metadata is harmless and will be replaced by a later attempt.
        }
    }

    public void Dispose()
    {
        httpClient.Dispose();
        GC.SuppressFinalize(this);
    }

    private sealed class RangeNotSupportedException : Exception
    {
    }

    private sealed record ResumeMetadata(long? Length, string? ETag, string? LastModified)
    {
        public bool IsCompatibleWith(ResumeMetadata current)
        {
            if (Length is > 0 && current.Length is > 0 && Length != current.Length)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(ETag) &&
                !string.IsNullOrWhiteSpace(current.ETag) &&
                !string.Equals(ETag, current.ETag, StringComparison.Ordinal))
            {
                return false;
            }

            return string.IsNullOrWhiteSpace(LastModified) ||
                   string.IsNullOrWhiteSpace(current.LastModified) ||
                   string.Equals(LastModified, current.LastModified, StringComparison.Ordinal);
        }
    }
}
