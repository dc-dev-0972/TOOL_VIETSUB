namespace TOOL_VIETSUB.Cloud.Translation;

public sealed class CloudTranslationOptions
{
    public const string SectionName = "CloudTranslation";

    public bool Enabled { get; set; } = true;

    public int WorkerPollMilliseconds { get; set; } = 750;

    public int WorkerLeaseMinutes { get; set; } = 5;

    public int ResultRetentionHours { get; set; } = 24;

    public int MaximumActiveJobsPerUser { get; set; } = 4;

    public int MaximumCues { get; set; } = 34;

    public int MaximumTargetCues { get; set; } = 30;

    public int MaximumRequestCharacters { get; set; } = 120_000;
}
