using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TOOL_VIETSUB_APP.TOOL_VIETSUB_UPDATER;

public static class AppUpdateSecurity
{
    public const long MaximumInstallerBytes = 1_073_741_824;

    public static void ValidateManifest(
        AppUpdateManifest manifest,
        Uri apiBaseUri,
        string? trustedPublicKeyPem = null)
    {
        if (manifest.SchemaVersion != 1
            || !string.Equals(manifest.AppId, "TOOL_VIETSUB", StringComparison.Ordinal)
            || !string.Equals(manifest.Channel, "stable", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(manifest.Platform, "win-x64", StringComparison.OrdinalIgnoreCase)
            || !SemanticVersion.TryParse(manifest.Version, out _)
            || (manifest.MinimumVersion is not null
                && !SemanticVersion.TryParse(manifest.MinimumVersion, out _))
            || manifest.InstallerSizeBytes <= 0
            || manifest.InstallerSizeBytes > MaximumInstallerBytes
            || manifest.InstallerSha256.Length != 64
            || !manifest.InstallerSha256.All(Uri.IsHexDigit)
            || !string.Equals(Path.GetFileName(manifest.InstallerFileName), manifest.InstallerFileName, StringComparison.Ordinal)
            || !manifest.InstallerFileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Thông tin bản cập nhật không hợp lệ.");
        }

        var packageUri = ResolvePackageUri(apiBaseUri, manifest.InstallerUrl);
        if (packageUri.Scheme != Uri.UriSchemeHttps && !packageUri.IsLoopback)
        {
            throw new InvalidDataException("Bộ cài cập nhật phải được tải qua HTTPS.");
        }

        VerifyManifestSignature(manifest, apiBaseUri, trustedPublicKeyPem);
    }

    public static Uri ResolvePackageUri(Uri apiBaseUri, string installerUrl)
    {
        if (!Uri.TryCreate(apiBaseUri, installerUrl, out var packageUri)
            || !string.Equals(packageUri.Scheme, apiBaseUri.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(packageUri.Host, apiBaseUri.Host, StringComparison.OrdinalIgnoreCase)
            || packageUri.Port != apiBaseUri.Port)
        {
            throw new InvalidDataException("Máy chủ cập nhật không được phép chuyển bộ cài sang địa chỉ khác.");
        }

        return packageUri;
    }

    public static string CreateSigningPayload(AppUpdateManifest manifest)
    {
        static string Normalize(string? value) => (value ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        return string.Join('\n',
            manifest.SchemaVersion.ToString(CultureInfo.InvariantCulture),
            manifest.AppId,
            manifest.Channel.ToLowerInvariant(),
            manifest.Platform.ToLowerInvariant(),
            manifest.Version,
            manifest.MinimumVersion ?? string.Empty,
            manifest.Mandatory ? "true" : "false",
            manifest.PublishedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            manifest.InstallerFileName,
            manifest.InstallerSizeBytes.ToString(CultureInfo.InvariantCulture),
            manifest.InstallerSha256.ToLowerInvariant(),
            Normalize(manifest.SignerThumbprint).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant(),
            Normalize(manifest.ReleaseNotes));
    }

    public static async Task VerifyFileAsync(
        string path,
        AppUpdateManifest manifest,
        CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != manifest.InstallerSizeBytes)
        {
            throw new InvalidDataException("Kích thước bộ cài không khớp với bản phát hành.");
        }

        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        var actualHash = Convert.ToHexString(hash);
        if (!actualHash.Equals(manifest.InstallerSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Mã SHA-256 của bộ cài không khớp. File tải xuống đã bị loại bỏ.");
        }
    }

    private static void VerifyManifestSignature(
        AppUpdateManifest manifest,
        Uri apiBaseUri,
        string? trustedPublicKeyPem)
    {
        var publicKeyPem = trustedPublicKeyPem
            ?? Environment.GetEnvironmentVariable("TOOL_VIETSUB_UPDATE_PUBLIC_KEY");
        var publicKeyPath = Environment.GetEnvironmentVariable("TOOL_VIETSUB_UPDATE_PUBLIC_KEY_PATH");
        if (string.IsNullOrWhiteSpace(publicKeyPath))
        {
            var installedKeyPath = Path.Combine(AppContext.BaseDirectory, "update-public-key.pem");
            if (File.Exists(installedKeyPath))
            {
                publicKeyPath = installedKeyPath;
            }
        }
        if (string.IsNullOrWhiteSpace(publicKeyPem)
            && !string.IsNullOrWhiteSpace(publicKeyPath)
            && File.Exists(publicKeyPath))
        {
            publicKeyPem = File.ReadAllText(publicKeyPath);
        }

        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            var allowUnsignedDevelopment = apiBaseUri.IsLoopback
                || string.Equals(
                    Environment.GetEnvironmentVariable("TOOL_VIETSUB_ALLOW_UNSIGNED_UPDATES"),
                    "1",
                    StringComparison.Ordinal);
            if (allowUnsignedDevelopment)
            {
                return;
            }

            throw new InvalidOperationException(
                "Ứng dụng chưa được cấu hình khóa công khai để xác minh bản cập nhật.");
        }

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(manifest.ManifestSignature);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("Chữ ký manifest cập nhật không hợp lệ.", exception);
        }

        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKeyPem);
        var payload = Encoding.UTF8.GetBytes(CreateSigningPayload(manifest));
        if (!rsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        {
            throw new InvalidDataException("Không thể xác minh chữ ký của bản cập nhật.");
        }
    }
}
