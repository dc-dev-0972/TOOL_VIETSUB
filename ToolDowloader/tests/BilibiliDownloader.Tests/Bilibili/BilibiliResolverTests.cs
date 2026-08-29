using System.Net;
using System.Text;
using BilibiliDownloader.Domain.Models;
using BilibiliDownloader.Infrastructure.Bilibili;
using BilibiliDownloader.Infrastructure.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BilibiliDownloader.Tests.Bilibili;

public sealed class BilibiliResolverTests
{
    [Fact]
    public async Task ResolveAsync_DashBackupUrls_PreservesCandidatesAndEstimatesSize()
    {
        var viewJson = """
            {"code":0,"data":{"title":"Long video","duration":3600,"pic":"https://i0.hdslb.com/pic.jpg","owner":{"name":"Author"},"pages":[{"cid":123,"duration":3600,"part":"Part 1"}]}}
            """;
        var playJson = """
            {"code":0,"data":{"dash":{"video":[{"id":80,"width":1920,"height":1080,"bandwidth":4000000,"codecs":"avc1","baseUrl":"https://primary.bilivideo.com/video","backupUrl":["https://backup.bilivideo.com/video"]}],"audio":[{"id":30280,"bandwidth":192000,"codecs":"mp4a","baseUrl":"https://primary.bilivideo.com/audio","backupUrl":["https://backup.bilivideo.com/audio"]}]}}}
            """;
        var calls = 0;
        using var httpClient = new HttpClient(new JsonHandler(_ => calls++ == 0 ? viewJson : playJson))
        {
            BaseAddress = new Uri("https://api.bilibili.com/")
        };
        var client = new BilibiliClient(
            httpClient,
            Options.Create(new BilibiliOptions()),
            NullLogger<BilibiliClient>.Instance);
        var resolver = new BilibiliResolver(client);

        var result = await resolver.ResolveAsync(
            new BilibiliUrlInfo(
                "BV1BLBeB9E9c",
                true,
                1,
                "https://www.bilibili.com/video/BV1BLBeB9E9c/"),
            CancellationToken.None);

        var stream = Assert.Single(result.Streams);
        Assert.Equal(2, stream.VideoUrls.Count);
        Assert.Equal(2, stream.AudioUrls.Count);
        Assert.Equal("https://backup.bilivideo.com/video", stream.VideoUrls[1]);
        Assert.Equal("https://backup.bilivideo.com/audio", stream.AudioUrls[1]);
        Assert.Equal(1_886_400_000, stream.FileSize);
    }

    private sealed class JsonHandler(Func<HttpRequestMessage, string> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var content = new StringContent(responseFactory(request), Encoding.UTF8, "application/json");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
