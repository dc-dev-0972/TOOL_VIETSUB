namespace TOOL_VIETSUB.Updates;

public sealed class AppUpdateOptions
{
    public const string SectionName = "AppUpdates";

    public string ReleaseDirectory { get; set; } = string.Empty;

    public long MaxInstallerBytes { get; set; } = 1_073_741_824;
}
