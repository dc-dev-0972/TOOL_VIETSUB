using System.Net;
using System.Net.Sockets;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Infrastructure.Bilibili;

public interface IRemoteUriValidator
{
    Task<Uri> ValidateMediaAsync(string url, CancellationToken cancellationToken);
    Task<Uri> ValidateImageAsync(string url, CancellationToken cancellationToken);
}

public sealed class SafeRemoteUriValidator : IRemoteUriValidator
{
    private static readonly string[] MediaHostSuffixes =
    [
        ".bilivideo.com",
        ".bilivideo.cn",
        ".bilibili.com",
        ".akamaized.net"
    ];

    private static readonly string[] ImageHostSuffixes =
    [
        ".hdslb.com",
        ".bilibili.com"
    ];

    public Task<Uri> ValidateMediaAsync(string url, CancellationToken cancellationToken) =>
        ValidateAsync(url, MediaHostSuffixes, cancellationToken);

    public Task<Uri> ValidateImageAsync(string url, CancellationToken cancellationToken) =>
        ValidateAsync(url, ImageHostSuffixes, cancellationToken);

    private static async Task<Uri> ValidateAsync(
        string url,
        IReadOnlyCollection<string> allowedSuffixes,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            IPAddress.TryParse(uri.IdnHost, out _) ||
            !allowedSuffixes.Any(suffix => uri.IdnHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
        {
            throw new AppException(AppErrorCode.NetworkError, "Media URL không thuộc nguồn Bilibili được hỗ trợ.");
        }

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(uri.IdnHost, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException exception)
        {
            throw new AppException(AppErrorCode.NetworkError, "Không thể phân giải máy chủ media.", exception);
        }

        if (addresses.Length == 0 || addresses.Any(RemoteAddressSafety.IsPrivateOrReserved))
        {
            throw new AppException(AppErrorCode.NetworkError, "Media URL trỏ tới địa chỉ mạng không an toàn.");
        }

        return uri;
    }
}
