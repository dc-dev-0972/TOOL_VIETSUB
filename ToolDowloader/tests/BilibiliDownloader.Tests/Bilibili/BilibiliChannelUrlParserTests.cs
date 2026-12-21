using BilibiliDownloader.Infrastructure.Bilibili;

namespace BilibiliDownloader.Tests.Bilibili;

public sealed class BilibiliChannelUrlParserTests
{
    private readonly BilibiliChannelUrlParser _parser = new();

    [Theory]
    [InlineData("2")]
    [InlineData("  123456  ")]
    [InlineData("'https://space.bilibili.com/3707036023916721'")]
    [InlineData("\"https://space.bilibili.com/3707036023916721\"")]
    [InlineData("https://space.bilibili.com/2")]
    [InlineData("https://space.bilibili.com/642389251")]
    [InlineData("https://space.bilibili.com/2/video")]
    [InlineData("https://www.bilibili.com/space/2/video?from=search")]
    public void Parse_ValidInput_ReturnsCanonicalChannel(string input)
    {
        var result = _parser.Parse(input);

        Assert.True(result.IsValid);
        Assert.True(result.ChannelId > 0);
        Assert.Equal($"https://space.bilibili.com/{result.ChannelId}/video", result.CanonicalUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("not-a-channel")]
    [InlineData("http://space.bilibili.com/2/video")]
    [InlineData("https://space.bilibili.com.evil.example/2/video")]
    [InlineData("https://space.bilibili.com@evil.example/2/video")]
    [InlineData("https://space.bilibili.com:8443/2/video")]
    public void Parse_UnsafeOrUnsupportedInput_ReturnsInvalid(string input)
    {
        var result = _parser.Parse(input);

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Error!);
    }
}
