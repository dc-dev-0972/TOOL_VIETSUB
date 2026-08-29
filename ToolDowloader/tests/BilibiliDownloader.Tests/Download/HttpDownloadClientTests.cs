using System.Net;
using System.Net.Http.Headers;
using BilibiliDownloader.Infrastructure.Bilibili;
using BilibiliDownloader.Infrastructure.Configuration;
using BilibiliDownloader.Infrastructure.Download;
using BilibiliDownloader.Application.Errors;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using BilibiliDownloader.Tests.Storage;

namespace BilibiliDownloader.Tests.Download;

public sealed class HttpDownloadClientTests
{
    [Fact]
    public async Task DownloadFileAsync_StreamsResponseToDisk()
    {
        using var directory = new TemporaryDirectory();
        var data = Enumerable.Range(0, 250_000).Select(index => (byte)(index % 251)).ToArray();
        using var client = CreateClient(new SequenceHandler((_, _) =>
            Task.FromResult(Response(HttpStatusCode.OK, data))));
        var target = Path.Combine(directory.Path, "video.part");
        var reports = new List<TransferProgress>();

        var bytes = await client.DownloadFileAsync(
            "https://media.test/video",
            target,
            1_000_000,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(reports.Add),
            CancellationToken.None);

        Assert.Equal(data.Length, bytes);
        Assert.Equal(data, await File.ReadAllBytesAsync(target));
        Assert.NotEmpty(reports);
    }

    [Fact]
    public async Task DownloadFileAsync_TransientFailure_Retries()
    {
        using var directory = new TemporaryDirectory();
        var calls = 0;
        using var client = CreateClient(new SequenceHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(calls == 1
                ? Response(HttpStatusCode.InternalServerError, [])
                : Response(HttpStatusCode.OK, [1, 2, 3]));
        }));

        var bytes = await client.DownloadFileAsync(
            "https://media.test/video",
            Path.Combine(directory.Path, "video.part"),
            100,
            1,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None);

        Assert.Equal(3, bytes);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task DownloadFileAsync_Cancelled_ThrowsCancellation()
    {
        using var directory = new TemporaryDirectory();
        using var client = CreateClient(new SequenceHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Response(HttpStatusCode.OK, []);
        }));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadFileAsync(
            "https://media.test/video",
            Path.Combine(directory.Path, "video.part"),
            100,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            cancellation.Token));
    }

    [Fact]
    public async Task DownloadFileAsync_PermanentNetworkFailure_ReturnsNetworkError()
    {
        using var directory = new TemporaryDirectory();
        using var client = CreateClient(new SequenceHandler((_, _) =>
            throw new HttpRequestException("connection reset")));

        var exception = await Assert.ThrowsAsync<AppException>(() => client.DownloadFileAsync(
            "https://media.test/video",
            Path.Combine(directory.Path, "video.part"),
            100,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None));

        Assert.Equal("NETWORK_ERROR", exception.PublicCode);
    }

    [Fact]
    public async Task DownloadFileAsync_PartialFile_ResumesWithRange()
    {
        using var directory = new TemporaryDirectory();
        var target = Path.Combine(directory.Path, "video.part");
        await File.WriteAllBytesAsync(target, [1, 2, 3]);
        using var client = CreateClient(new SequenceHandler((request, _) =>
        {
            Assert.Equal(3, request.Headers.Range?.Ranges.Single().From);
            var response = Response(HttpStatusCode.PartialContent, [4, 5, 6]);
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(3, 5, 6);
            return Task.FromResult(response);
        }));

        var bytes = await client.DownloadFileAsync(
            "https://media.test/video",
            target,
            100,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None);

        Assert.Equal(6, bytes);
        Assert.Equal([1, 2, 3, 4, 5, 6], await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task DownloadFileAsync_ServerIgnoresRange_RestartsSafely()
    {
        using var directory = new TemporaryDirectory();
        var target = Path.Combine(directory.Path, "video.part");
        await File.WriteAllBytesAsync(target, [9, 9, 9]);
        using var client = CreateClient(new SequenceHandler((request, _) =>
        {
            Assert.NotNull(request.Headers.Range);
            return Task.FromResult(Response(HttpStatusCode.OK, [1, 2, 3, 4]));
        }));

        await client.DownloadFileAsync(
            "https://media.test/video",
            target,
            100,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None);

        Assert.Equal([1, 2, 3, 4], await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task DownloadFileAsync_PrimaryExpired_UsesBackupUrl()
    {
        using var directory = new TemporaryDirectory();
        var requestedHosts = new List<string>();
        using var client = CreateClient(new SequenceHandler((request, _) =>
        {
            requestedHosts.Add(request.RequestUri!.Host);
            return Task.FromResult(request.RequestUri.Host == "primary.test"
                ? Response(HttpStatusCode.Forbidden, [])
                : Response(HttpStatusCode.OK, [1, 2, 3]));
        }));

        var bytes = await client.DownloadFileAsync(
            ["https://primary.test/video", "https://backup.test/video"],
            Path.Combine(directory.Path, "video.part"),
            100,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None);

        Assert.Equal(3, bytes);
        Assert.Equal(["primary.test", "backup.test"], requestedHosts);
    }

    [Fact]
    public async Task DownloadFileAsync_TruncatedResponse_IsNotAcceptedAsComplete()
    {
        using var directory = new TemporaryDirectory();
        var target = Path.Combine(directory.Path, "video.part");
        using var client = CreateClient(new SequenceHandler((_, _) =>
        {
            var response = Response(HttpStatusCode.OK, [1, 2, 3]);
            response.Content.Headers.ContentLength = 5;
            return Task.FromResult(response);
        }));

        var exception = await Assert.ThrowsAsync<AppException>(() => client.DownloadFileAsync(
            "https://media.test/video",
            target,
            100,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None));

        Assert.Equal("NETWORK_ERROR", exception.PublicCode);
        Assert.Equal(3, new FileInfo(target).Length);
    }

    [Fact]
    public async Task DownloadFileAsync_LargeRangeCapableFile_DownloadsSegmentsInParallel()
    {
        using var directory = new TemporaryDirectory();
        var data = Enumerable.Range(0, 80).Select(value => (byte)value).ToArray();
        var rangeRequests = 0;
        using var client = CreateClient(new SequenceHandler((request, _) =>
        {
            var requestedRange = request.Headers.Range?.Ranges.SingleOrDefault();
            if (requestedRange is null)
            {
                var initial = Response(HttpStatusCode.OK, data);
                initial.Headers.AcceptRanges.Add("bytes");
                return Task.FromResult(initial);
            }

            Interlocked.Increment(ref rangeRequests);
            var start = requestedRange.From!.Value;
            var end = requestedRange.To!.Value;
            var segment = data[(int)start..((int)end + 1)];
            var response = Response(HttpStatusCode.PartialContent, segment);
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, data.Length);
            return Task.FromResult(response);
        }), segmentThresholdBytes: 1, parallelSegments: 4);
        var target = Path.Combine(directory.Path, "video.part");

        var bytes = await client.DownloadFileAsync(
            "https://media.test/video",
            target,
            1_000,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None);

        Assert.Equal(data.Length, bytes);
        Assert.Equal(4, rangeRequests);
        Assert.Equal(data, await File.ReadAllBytesAsync(target));
        Assert.Empty(Directory.EnumerateFiles(directory.Path, "*.segment-*.part"));
    }

    [Fact]
    public async Task DownloadFileAsync_ResumeMetadata_SendsIfRangeValidator()
    {
        using var directory = new TemporaryDirectory();
        var target = Path.Combine(directory.Path, "video.part");
        using (var firstClient = CreateClient(new SequenceHandler((_, _) =>
               {
                   var truncated = Response(HttpStatusCode.OK, [1, 2, 3]);
                   truncated.Content.Headers.ContentLength = 5;
                   truncated.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
                   return Task.FromResult(truncated);
               })))
        {
            await Assert.ThrowsAsync<AppException>(() => firstClient.DownloadFileAsync(
                "https://media.test/video",
                target,
                100,
                0,
                TimeSpan.FromSeconds(5),
                new InlineProgress<TransferProgress>(_ => { }),
                CancellationToken.None));
        }

        using var resumedClient = CreateClient(new SequenceHandler((request, _) =>
        {
            Assert.Equal("\"v1\"", request.Headers.IfRange?.EntityTag?.Tag);
            var response = Response(HttpStatusCode.PartialContent, [4, 5]);
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(3, 4, 5);
            response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            return Task.FromResult(response);
        }));

        await resumedClient.DownloadFileAsync(
            "https://media.test/video",
            target,
            100,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None);

        Assert.Equal([1, 2, 3, 4, 5], await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(target + ".resume.json"));
    }

    [Fact]
    public async Task DownloadFileAsync_ServerAdvertisesButRejectsRanges_FallsBackToSingleStream()
    {
        using var directory = new TemporaryDirectory();
        var data = Enumerable.Range(0, 80).Select(value => (byte)value).ToArray();
        var singleStreamRequests = 0;
        using var client = CreateClient(new SequenceHandler((request, _) =>
        {
            if (request.Headers.Range is not null)
            {
                return Task.FromResult(Response(HttpStatusCode.OK, data));
            }

            singleStreamRequests++;
            var response = Response(HttpStatusCode.OK, data);
            if (singleStreamRequests == 1)
            {
                response.Headers.AcceptRanges.Add("bytes");
            }

            return Task.FromResult(response);
        }), segmentThresholdBytes: 1, parallelSegments: 4);
        var target = Path.Combine(directory.Path, "video.part");

        await client.DownloadFileAsync(
            "https://media.test/video",
            target,
            1_000,
            0,
            TimeSpan.FromSeconds(5),
            new InlineProgress<TransferProgress>(_ => { }),
            CancellationToken.None);

        Assert.Equal(2, singleStreamRequests);
        Assert.Equal(data, await File.ReadAllBytesAsync(target));
    }

    private static HttpDownloadClient CreateClient(
        HttpMessageHandler handler,
        long segmentThresholdBytes = 64L * 1024 * 1024,
        int parallelSegments = 4) => new(
        new HttpClient(handler),
        new PassThroughUriValidator(),
        Options.Create(new DownloadOptions
        {
            ProgressIntervalMilliseconds = 1,
            BufferSize = 4096,
            SegmentThresholdBytes = segmentThresholdBytes,
            ParallelSegmentCount = parallelSegments
        }),
        NullLogger<HttpDownloadClient>.Instance);

    private static HttpResponseMessage Response(HttpStatusCode status, byte[] data)
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(data) };
        response.Content.Headers.ContentLength = data.Length;
        return response;
    }

    private sealed class SequenceHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => callback(request, cancellationToken);
    }

    private sealed class PassThroughUriValidator : IRemoteUriValidator
    {
        public Task<Uri> ValidateMediaAsync(string url, CancellationToken cancellationToken) =>
            Task.FromResult(new Uri(url));

        public Task<Uri> ValidateImageAsync(string url, CancellationToken cancellationToken) =>
            Task.FromResult(new Uri(url));
    }

    private sealed class InlineProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }
}
