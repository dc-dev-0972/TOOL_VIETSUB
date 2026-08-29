namespace TOOL_VIETSUB.Updates;

public sealed record AppUpdateReleaseManifest(
    int SchemaVersion,
    string AppId,
    string Channel,
    string Platform,
    string Version,
    string? MinimumVersion,
    bool Mandatory,
    DateTimeOffset PublishedAtUtc,
    string InstallerFileName,
    long InstallerSizeBytes,
    string InstallerSha256,
    string? SignerThumbprint,
    string ReleaseNotes,
    string ManifestSignature);

public sealed record AppUpdateManifestResponse(
    int SchemaVersion,
    string AppId,
    string Channel,
    string Platform,
    string Version,
    string? MinimumVersion,
    bool Mandatory,
    DateTimeOffset PublishedAtUtc,
    string InstallerFileName,
    string InstallerUrl,
    long InstallerSizeBytes,
    string InstallerSha256,
    string? SignerThumbprint,
    string ReleaseNotes,
    string ManifestSignature);
