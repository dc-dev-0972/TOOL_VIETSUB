using System.Net;
using BilibiliDownloader.Infrastructure.Bilibili;

namespace BilibiliDownloader.Tests.Bilibili;

public sealed class RemoteAddressSafetyTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.1.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.1.1")]
    [InlineData("100.64.1.1")]
    [InlineData("::1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    public void IsPrivateOrReserved_UnsafeRanges_ReturnsTrue(string value)
    {
        Assert.True(RemoteAddressSafety.IsPrivateOrReserved(IPAddress.Parse(value)));
    }

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    public void IsPrivateOrReserved_PublicAddresses_ReturnsFalse(string value)
    {
        Assert.False(RemoteAddressSafety.IsPrivateOrReserved(IPAddress.Parse(value)));
    }
}
