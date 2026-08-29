using System.Text.Json;
using Microsoft.Extensions.Options;

namespace TOOL_VIETSUB.Updates;

public sealed class ReleaseManifestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _releaseDirectory;
    private readonly long _maxInstallerBytes;

    public ReleaseManifestStore(
        IOptions<AppUpdateOptions> options,
        IWebHostEnvironment environment)
    {
        var configuredDirectory = options.Value.ReleaseDirectory;
        _releaseDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredDirectory)
            ? Path.Combine(environment.ContentRootPath, "Releases")
            : configuredDirectory);
        _maxInstallerBytes = options.Value.MaxInstallerBytes;
    }

    public async Task<AppUpdateReleaseManifest?> GetLatestAsync(
        string channel,
        string platform,
        CancellationToken cancellationToken)
    {
        var normalizedChannel = NormalizeSegment(channel, "channel");
        var normalizedPlatform = NormalizeSegment(platform, "platform");
        var manifestPath = ResolveWithinReleaseDirectory(
            normalizedChannel,
            normalizedPlatform,
            "latest.json");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        await using var stream = new FileStream(
            manifestPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 16 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var manifest = await JsonSerializer.DeserializeAsync<AppUpdateReleaseManifest>(
            stream,
            JsonOptions,
            cancellationToken);
        if (manifest is null)
        {
            throw new InvalidDataException("Release manifest is empty.");
        }

        ValidateManifest(manifest, normalizedChannel, normalizedPlatform);
        var installerPath = ResolveInstallerPath(manifest);
        var installer = new FileInfo(installerPath);
        if (!installer.Exists || installer.Length != manifest.InstallerSizeBytes)
        {
            throw new InvalidDataException("Release installer is missing or its size does not match the manifest.");
        }

        return manifest;
    }

    public string ResolveInstallerPath(AppUpdateReleaseManifest manifest) =>
        ResolveWithinReleaseDirectory(manifest.Channel, manifest.Platform, manifest.InstallerFileName);

    private void ValidateManifest(
        AppUpdateReleaseManifest manifest,
        string expectedChannel,
        string expectedPlatform)
    {
        if (manifest.SchemaVersion != 1
            || !string.Equals(manifest.AppId, "TOOL_VIETSUB", StringComparison.Ordinal)
            || !string.Equals(manifest.Channel, expectedChannel, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(manifest.Platform, expectedPlatform, StringComparison.OrdinalIgnoreCase)
            || !Version.TryParse(manifest.Version.Split('-', 2)[0], out _)
            || manifest.InstallerSizeBytes <= 0
            || manifest.InstallerSizeBytes > _maxInstallerBytes
            || manifest.InstallerSha256.Length != 64
            || !manifest.InstallerSha256.All(Uri.IsHexDigit)
            || string.IsNullOrWhiteSpace(manifest.ManifestSignature))
        {
            throw new InvalidDataException("Release manifest is invalid.");
        }

        var fileName = Path.GetFileName(manifest.InstallerFileName);
        if (!string.Equals(fileName, manifest.InstallerFileName, StringComparison.Ordinal)
            || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Release installer file name is invalid.");
        }
    }

    private string ResolveWithinReleaseDirectory(params string[] segments)
    {
        var candidate = Path.GetFullPath(segments.Aggregate(_releaseDirectory, Path.Combine));
        var prefix = _releaseDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _releaseDirectory
            : _releaseDirectory + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Release path escapes the configured directory.");
        }

        return candidate;
    }

    private static string NormalizeSegment(string value, string name)
    {
        var normalized = value.Trim().ToLowerInvariant();
        if (normalized.Length is < 1 or > 32
            || normalized.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
        {
            throw new ArgumentException($"Invalid {name}.", name);
        }

        return normalized;
    }
}
