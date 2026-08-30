using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using BilibiliDownloader.Infrastructure.Bilibili;
using BilibiliDownloader.Infrastructure.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BilibiliDownloader.Tests.Bilibili;

public sealed partial class WbiSignatureServiceTests
{
    [Fact]
    public async Task SignAsync_NavigationKeys_CreatesSignatureAndCachesKeys()
    {
        var navigationCalls = 0;
        const string json = """
            {"code":-101,"data":{"wbi_img":{"img_url":"https://i0.hdslb.com/bfs/wbi/0123456789abcdef0123456789abcdef.png","sub_url":"https://i0.hdslb.com/bfs/wbi/fedcba9876543210fedcba9876543210.png"}}}
            """;
        using var httpClient = new HttpClient(new JsonHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/x/frontend/finger/spi")
            {
                return """
                    {"code":0,"data":{"b_3":"11111111-1111-1111-1111-111111111111infoc","b_4":"YW5vbnltb3VzLXNlc3Npb24vKz0="}}
                    """;
            }

            navigationCalls++;
            return json;
        }))
        {
            BaseAddress = new Uri("https://api.bilibili.com/")
        };
        var client = new BilibiliClient(
            httpClient,
            Options.Create(new BilibiliOptions()),
            NullLogger<BilibiliClient>.Instance);
        using var service = new WbiSignatureService(client);

        var first = await service.SignAsync(
            new Dictionary<string, string> { ["mid"] = "2", ["pn"] = "1" },
            CancellationToken.None);
        var second = await service.SignAsync(
            new Dictionary<string, string> { ["mid"] = "2", ["pn"] = "2" },
            CancellationToken.None);

        Assert.Contains("mid=2", first, StringComparison.Ordinal);
        Assert.Contains("pn=1", first, StringComparison.Ordinal);
        Assert.Contains("wts=", first, StringComparison.Ordinal);
        Assert.Matches(SignaturePattern(), first);
        Assert.Matches(SignaturePattern(), second);
        Assert.Equal(1, navigationCalls);
    }

    [GeneratedRegex("(?:^|&)w_rid=[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex SignaturePattern();

    private sealed class JsonHandler(Func<HttpRequestMessage, string> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseFactory(request), Encoding.UTF8, "application/json")
            });
    }
}
