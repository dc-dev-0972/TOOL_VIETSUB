using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Infrastructure.Bilibili;

public interface IWbiSignatureService
{
    Task<string> SignAsync(
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken);
}

public sealed class WbiSignatureService(BilibiliClient client) : IWbiSignatureService, IDisposable
{
    private static readonly int[] MixinKeyOrder =
    [
        46, 47, 18, 2, 53, 8, 23, 32, 15, 50, 10, 31, 58, 3, 45, 35,
        27, 43, 5, 49, 33, 9, 42, 19, 29, 28, 14, 39, 12, 38, 41, 13,
        37, 48, 7, 16, 24, 55, 40, 61, 26, 17, 0, 1, 60, 51, 30, 4,
        22, 25, 54, 21, 56, 59, 6, 63, 57, 62, 11, 36, 20, 34, 44, 52
    ];

    private readonly SemaphoreSlim _keyGate = new(1, 1);
    private string? _mixinKey;
    private DateTime _keyExpiresAtUtc;

    public async Task<string> SignAsync(
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var mixinKey = await GetMixinKeyAsync(cancellationToken).ConfigureAwait(false);
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var parameter in parameters)
        {
            values[parameter.Key] = parameter.Value;
        }

        values["wts"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var query = string.Join('&', values.Select(pair =>
            $"{Encode(pair.Key)}={Encode(SanitizeValue(pair.Value))}"));
#pragma warning disable CA5351 // WBI specifies MD5 as a request checksum, not as a security primitive.
        var digest = MD5.HashData(Encoding.UTF8.GetBytes(query + mixinKey));
#pragma warning restore CA5351
        var signature = Convert.ToHexStringLower(digest);
        return $"{query}&w_rid={signature}";
    }

    private async Task<string> GetMixinKeyAsync(CancellationToken cancellationToken)
    {
        if (_mixinKey is not null && DateTime.UtcNow < _keyExpiresAtUtc)
        {
            return _mixinKey;
        }

        await _keyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_mixinKey is not null && DateTime.UtcNow < _keyExpiresAtUtc)
            {
                return _mixinKey;
            }

            using var document = await client.GetNavigationAsync(cancellationToken).ConfigureAwait(false);
            if (!document.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("wbi_img", out var wbi) ||
                !wbi.TryGetProperty("img_url", out var imgUrlElement) ||
                !wbi.TryGetProperty("sub_url", out var subUrlElement))
            {
                throw new AppException(
                    AppErrorCode.ChannelNotAvailable,
                    "Bilibili không cung cấp khóa ký request kênh hợp lệ.");
            }

            var rawKey = ExtractKey(imgUrlElement.GetString()) + ExtractKey(subUrlElement.GetString());
            if (rawKey.Length < 64)
            {
                throw new AppException(
                    AppErrorCode.ChannelNotAvailable,
                    "Khóa ký request kênh Bilibili không hợp lệ.");
            }

            var builder = new StringBuilder(MixinKeyOrder.Length);
            foreach (var index in MixinKeyOrder)
            {
                builder.Append(rawKey[index]);
            }

            _mixinKey = builder.ToString(0, 32);
            _keyExpiresAtUtc = DateTime.UtcNow.AddMinutes(30);
            return _mixinKey;
        }
        catch (JsonException exception)
        {
            throw new AppException(
                AppErrorCode.ChannelNotAvailable,
                "Bilibili trả về khóa ký request không hợp lệ.",
                exception);
        }
        finally
        {
            _keyGate.Release();
        }
    }

    private static string ExtractKey(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return string.Empty;
        }

        return Path.GetFileNameWithoutExtension(uri.AbsolutePath);
    }

    private static string SanitizeValue(string value)
    {
        Span<char> invalid = ['!', '\'', '(', ')', '*'];
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (!invalid.Contains(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static string Encode(string value) => Uri.EscapeDataString(value);

    public void Dispose() => _keyGate.Dispose();
}
