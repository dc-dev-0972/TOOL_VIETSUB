namespace TOOL_VIETSUB.Showcase;

public sealed class ShowcaseMediaOptions
{
    public const string SectionName = "ShowcaseMedia";
    public const long MaximumVideoBytes = 524_288_000;
    public const long MaximumPosterBytes = 20_971_520;
    public const long MaximumRequestBytes = 550_502_400;

    public string RootDirectory { get; set; } = string.Empty;

    public long MaxVideoBytes { get; set; } = MaximumVideoBytes;

    public long MaxPosterBytes { get; set; } = 5_242_880;
}
