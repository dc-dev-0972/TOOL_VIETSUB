using System.Net;
using System.Text;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Domain.Models;
using BilibiliDownloader.Infrastructure.Bilibili;
using BilibiliDownloader.Infrastructure.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BilibiliDownloader.Tests.Bilibili;

public sealed class BilibiliChannelResolverTests
{
    [Fact]
    public async Task ResolveAndScan_PublicContract_ParsesChannelVideosAndParts()
    {
        using var httpClient = new HttpClient(new ContractHandler())
        {
            BaseAddress = new Uri("https://api.bilibili.com/")
        };
        var client = new BilibiliClient(
            httpClient,
            Options.Create(new BilibiliOptions()),
            NullLogger<BilibiliClient>.Instance);
        var resolver = new BilibiliChannelResolver(client, new FixedSignatureService());

        var channel = await resolver.ResolveChannelAsync(
            new BilibiliChannelInput(2, true, "https://space.bilibili.com/2/video"),
            CancellationToken.None);
        var page = await resolver.GetVideosPageAsync(2, 1, 30, CancellationToken.None);
        var parts = await resolver.GetVideoPartsAsync("BV1BLBeB9E9c", CancellationToken.None);

        Assert.Equal(2, channel.ChannelId);
        Assert.Equal("Kênh kiểm thử", channel.DisplayName);
        Assert.Equal(42, channel.ReportedVideoCount);
        var video = Assert.Single(page.Items);
        Assert.Equal("BV1BLBeB9E9c", video.Bvid);
        Assert.True(video.IsMultipart);
        Assert.Equal(2, parts.Count);
        Assert.Equal("Phần hai", parts[1].PartTitle);
    }

    [Theory]
    [InlineData(HttpStatusCode.PreconditionFailed)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task GetVideosPage_RateLimitHttpStatus_MapsToRateLimited(HttpStatusCode statusCode)
    {
        using var httpClient = new HttpClient(new StatusHandler(statusCode))
        {
            BaseAddress = new Uri("https://api.bilibili.com/")
        };
        var client = new BilibiliClient(
            httpClient,
            Options.Create(new BilibiliOptions()),
            NullLogger<BilibiliClient>.Instance);
        var resolver = new BilibiliChannelResolver(client, new FixedSignatureService());

        var exception = await Assert.ThrowsAsync<AppException>(
            () => resolver.GetVideosPageAsync(2, 1, 30, CancellationToken.None));

        Assert.Equal(AppErrorCode.RateLimited, exception.Code);
    }

    private sealed class FixedSignatureService : IWbiSignatureService
    {
        public Task<string> SignAsync(
            IReadOnlyDictionary<string, string> parameters,
            CancellationToken cancellationToken) => Task.FromResult("mid=2&pn=1&ps=30&wts=1&w_rid=abc");
    }

    private sealed class ContractHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/x/space/wbi/arc/search")
            {
                var cookie = Assert.Single(request.Headers.GetValues("Cookie"));
                Assert.Contains("buvid3=", cookie, StringComparison.Ordinal);
                Assert.Contains("buvid4=", cookie, StringComparison.Ordinal);
                Assert.Contains("b_nut=", cookie, StringComparison.Ordinal);
            }

            var json = path switch
            {
                "/x/web-interface/card" => """
                    {"code":0,"data":{"card":{"mid":"2","name":"Kênh kiểm thử","face":"//i0.hdslb.com/avatar.jpg"},"archive_count":42}}
                    """,
                "/x/space/wbi/arc/search" => """
                    {"code":0,"data":{"page":{"count":1},"list":{"vlist":[{"bvid":"BV1BLBeB9E9c","title":"Video nhiều phần","author":"Kênh kiểm thử","pic":"//i0.hdslb.com/pic.jpg","length":"01:02","created":1700000000,"is_union_video":1}]}}}
                    """,
                "/x/frontend/finger/spi" => """
                    {"code":0,"data":{"b_3":"11111111-1111-1111-1111-111111111111infoc","b_4":"YW5vbnltb3VzLXNlc3Npb24vKz0="}}
                    """,
                "/x/web-interface/view" => """
                    {"code":0,"data":{"pages":[{"page":1,"part":"Phần một","duration":30},{"page":2,"part":"Phần hai","duration":32}]}}
                    """,
                _ => "{\"code\":-404,\"message\":\"not found\"}"
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class StatusHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode));
    }
}
