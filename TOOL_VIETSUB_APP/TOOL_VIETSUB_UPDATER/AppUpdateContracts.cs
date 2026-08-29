namespace TOOL_VIETSUB_APP.TOOL_VIETSUB_UPDATER;

public sealed record AppUpdateManifest(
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

public sealed record AppUpdateViewState(
    string Status,
    string CurrentVersion,
    string? LatestVersion,
    bool UpdateAvailable,
    bool Mandatory,
    int ProgressPercent,
    long BytesDownloaded,
    long TotalBytes,
    string? ReleaseNotes,
    string? ErrorCode,
    string Message);

internal sealed record PendingUpdateRecord(
    string Version,
    string InstallerPath,
    DateTimeOffset LaunchedAtUtc);
