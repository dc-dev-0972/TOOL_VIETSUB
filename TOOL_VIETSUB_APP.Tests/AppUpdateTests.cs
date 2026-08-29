using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TOOL_VIETSUB.Updates;
using TOOL_VIETSUB_APP.TOOL_VIETSUB_UPDATER;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class AppUpdateTests : IDisposable
{
    private readonly string _tempDirectory = Path.Combine(
        Path.GetTempPath(),
        "tool-vietsub-update-tests",
        Guid.NewGuid().ToString("N"));

    public AppUpdateTests()
    {
        Directory.CreateDirectory(_tempDirectory);
    }

    [Theory]
    [InlineData("1.0.1", "1.0.0", 1)]
    [InlineData("2.0.0", "10.0.0", -1)]
    [InlineData("1.0.0", "1.0.0-beta.2", 1)]
    [InlineData("1.0.0-beta.10", "1.0.0-beta.2", 1)]
    [InlineData("1.0.0-alpha", "1.0.0-beta", -1)]
    public void SemanticVersion_UsesSemverOrdering(string left, string right, int expectedSign)
    {
        var comparison = SemanticVersion.Parse(left).CompareTo(SemanticVersion.Parse(right));

        Assert.Equal(expectedSign, Math.Sign(comparison));
    }

    [Theory]
    [InlineData("1.0.0-beta.01")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0_beta")]
    public void SemanticVersion_RejectsInvalidVersions(string value)
    {
        Assert.False(SemanticVersion.TryParse(value, out _));
    }

    [Fact]
    public void ValidateManifest_AcceptsValidSignature_AndRejectsTampering()
    {
        using var rsa = RSA.Create(2048);
        var manifest = CreateManifest(new byte[] { 1, 2, 3, 4 }) with
        {
            ManifestSignature = string.Empty,
        };
        var signature = rsa.SignData(
            Encoding.UTF8.GetBytes(AppUpdateSecurity.CreateSigningPayload(manifest)),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        manifest = manifest with { ManifestSignature = Convert.ToBase64String(signature) };
        var publicKey = rsa.ExportSubjectPublicKeyInfoPem();
        var serverUri = new Uri("https://updates.example.com/");

        AppUpdateSecurity.ValidateManifest(manifest, serverUri, publicKey);
        var tampered = manifest with { ReleaseNotes = manifest.ReleaseNotes + " modified" };

        Assert.Throws<InvalidDataException>(() =>
            AppUpdateSecurity.ValidateManifest(tampered, serverUri, publicKey));
    }

    [Fact]
    public async Task VerifyFileAsync_RejectsModifiedInstaller()
    {
        var bytes = RandomNumberGenerator.GetBytes(32 * 1024);
        var path = Path.Combine(_tempDirectory, "setup.exe");
        await File.WriteAllBytesAsync(path, bytes);
        var manifest = CreateManifest(bytes);

        await AppUpdateSecurity.VerifyFileAsync(path, manifest, CancellationToken.None);
        bytes[0] ^= 0xff;
        await File.WriteAllBytesAsync(path, bytes);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            AppUpdateSecurity.VerifyFileAsync(path, manifest, CancellationToken.None));
    }

    [Fact]
    public async Task Downloader_ResumesPartialFile_AndVerifiesResult()
    {
        var bytes = RandomNumberGenerator.GetBytes(384 * 1024);
        var manifest = CreateManifest(bytes);
        var versionDirectory = Path.Combine(_tempDirectory, manifest.Version);
        Directory.CreateDirectory(versionDirectory);
        var partialPath = Path.Combine(versionDirectory, manifest.InstallerFileName + ".partial");
        const int existingLength = 91_337;
        await File.WriteAllBytesAsync(partialPath, bytes[..existingLength]);
        var handler = new RangeHandler(bytes, existingLength);
        using var client = new HttpClient(handler);
        var downloader = new UpdatePackageDownloader(
            client,
            new Uri("https://updates.example.com/"),
            _tempDirectory);

        var result = await downloader.DownloadAsync(manifest, progress: null, CancellationToken.None);

        Assert.True(handler.RangeWasRequested);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(result));
        Assert.False(File.Exists(partialPath));
    }

    [Fact]
    public async Task ReleaseTool_ProducesManifestAcceptedByDesktopUpdater()
    {
        using var rsa = RSA.Create(2048);
        var privateKeyPath = Path.Combine(_tempDirectory, "private.pem");
        var publicKeyPath = Path.Combine(_tempDirectory, "public.pem");
        var installerPath = Path.Combine(_tempDirectory, "TOOL_VIETSUB_Setup_1.2.3_win-x64.exe");
        var manifestPath = Path.Combine(_tempDirectory, "latest.json");
        await File.WriteAllTextAsync(privateKeyPath, rsa.ExportPkcs8PrivateKeyPem());
        await File.WriteAllBytesAsync(installerPath, RandomNumberGenerator.GetBytes(48 * 1024));

        var publicKeyExitCode = await ReleaseTool.RunAsync([
            "public-key",
            "--private-key", privateKeyPath,
            "--output", publicKeyPath,
        ]);
        var manifestExitCode = await ReleaseTool.RunAsync([
            "manifest",
            "--installer", installerPath,
            "--output", manifestPath,
            "--private-key", privateKeyPath,
            "--version", "1.2.3",
            "--channel", "stable",
            "--platform", "win-x64",
            "--mandatory", "false",
        ]);
        var release = JsonSerializer.Deserialize<AppUpdateReleaseManifest>(
            await File.ReadAllTextAsync(manifestPath),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(release);
        var manifest = new AppUpdateManifest(
            release.SchemaVersion,
            release.AppId,
            release.Channel,
            release.Platform,
            release.Version,
            release.MinimumVersion,
            release.Mandatory,
            release.PublishedAtUtc,
            release.InstallerFileName,
            "https://updates.example.com/api/v1/app-updates/packages/stable/win-x64",
            release.InstallerSizeBytes,
            release.InstallerSha256,
            release.SignerThumbprint,
            release.ReleaseNotes,
            release.ManifestSignature);

        Assert.Equal(0, publicKeyExitCode);
        Assert.Equal(0, manifestExitCode);
        AppUpdateSecurity.ValidateManifest(
            manifest,
            new Uri("https://updates.example.com/"),
            await File.ReadAllTextAsync(publicKeyPath));
        await AppUpdateSecurity.VerifyFileAsync(installerPath, manifest, CancellationToken.None);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private static AppUpdateManifest CreateManifest(byte[] installerBytes) => new(
        1,
        "TOOL_VIETSUB",
        "stable",
        "win-x64",
        "1.2.3",
        "1.0.0",
        false,
        new DateTimeOffset(2026, 8, 26, 8, 0, 0, TimeSpan.Zero),
        "TOOL_VIETSUB_Setup_1.2.3_win-x64.exe",
        "https://updates.example.com/api/v1/app-updates/packages/stable/win-x64",
        installerBytes.Length,
        Convert.ToHexString(SHA256.HashData(installerBytes)).ToLowerInvariant(),
        null,
        "Security and stability update.",
        Convert.ToBase64String(new byte[256]));

    private sealed class RangeHandler(byte[] content, int expectedRangeStart) : HttpMessageHandler
    {
        public bool RangeWasRequested { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Assert.Equal(new Uri("https://updates.example.com/api/v1/app-updates/packages/stable/win-x64"), request.RequestUri);
            Assert.Equal(expectedRangeStart, request.Headers.Range?.Ranges.Single().From);
            RangeWasRequested = true;
            var remaining = content[expectedRangeStart..];
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(remaining),
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(
                expectedRangeStart,
                content.Length - 1,
                content.Length);
            return Task.FromResult(response);
        }
    }
}
