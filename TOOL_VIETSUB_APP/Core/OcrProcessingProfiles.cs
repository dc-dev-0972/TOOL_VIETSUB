using System.Globalization;

namespace TOOL_VIETSUB_APP.Core;

public static class OcrProcessingProfiles
{
    public const string Fast = "FAST";
    public const string Balanced = "BALANCED";
    public const string Accurate = "ACCURATE";
    public const string StrategyVersion = "2";

    private const string ProfileParameter = "ocrProcessingProfile";
    private const string StrategyParameter = "ocrStrategyVersion";

    public static string Normalize(string? value) => (value ?? string.Empty)
        .Trim()
        .ToUpperInvariant() switch
        {
            Fast => Fast,
            Accurate => Accurate,
            _ => Balanced,
        };

    public static void WriteJobParameters(
        IDictionary<string, string> parameters,
        string? profile)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var options = Resolve(Normalize(profile));
        parameters[ProfileParameter] = options.Profile;
        parameters[StrategyParameter] = StrategyVersion;
        parameters["ocrSampleIntervalMilliseconds"] = options.SampleIntervalMilliseconds
            .ToString(CultureInfo.InvariantCulture);
        parameters["ocrSafetyRefreshMilliseconds"] = options.SafetyRefreshMilliseconds
            .ToString(CultureInfo.InvariantCulture);
    }

    public static OcrProcessingOptions ResolveForJob(
        LocalJob job,
        ProjectSettings settings,
        double durationSeconds)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(settings);

        if (!job.Parameters.TryGetValue(StrategyParameter, out var strategy)
            || !string.Equals(strategy, StrategyVersion, StringComparison.Ordinal))
        {
            var legacyInterval = Math.Clamp(settings.OcrSampleIntervalMilliseconds, 200, 5000);
            if (durationSeconds >= 30 * 60)
            {
                legacyInterval = Math.Max(legacyInterval, 1000);
            }

            return new OcrProcessingOptions(
                Profile: "LEGACY",
                SampleIntervalMilliseconds: legacyInterval,
                SafetyRefreshMilliseconds: 2000,
                MaximumInputWidth: 1280,
                ChangeThresholdRatio: 0.0045,
                ChangeDriven: false);
        }

        var profile = job.Parameters.TryGetValue(ProfileParameter, out var snapshottedProfile)
            ? snapshottedProfile
            : settings.OcrProcessingProfile;
        var resolved = Resolve(profile);

        var interval = TryReadMilliseconds(
            job.Parameters,
            "ocrSampleIntervalMilliseconds",
            resolved.SampleIntervalMilliseconds,
            200,
            1000);
        var refresh = TryReadMilliseconds(
            job.Parameters,
            "ocrSafetyRefreshMilliseconds",
            resolved.SafetyRefreshMilliseconds,
            2000,
            15000);
        return resolved with
        {
            SampleIntervalMilliseconds = interval,
            SafetyRefreshMilliseconds = Math.Max(refresh, interval),
        };
    }

    public static OcrProcessingOptions Resolve(string? profile) => Normalize(profile) switch
    {
        Fast => new OcrProcessingOptions(
            Fast,
            SampleIntervalMilliseconds: 500,
            SafetyRefreshMilliseconds: 10000,
            MaximumInputWidth: 960,
            ChangeThresholdRatio: 0.025,
            ChangeDriven: true),
        Accurate => new OcrProcessingOptions(
            Accurate,
            SampleIntervalMilliseconds: 200,
            SafetyRefreshMilliseconds: 4000,
            MaximumInputWidth: 1280,
            ChangeThresholdRatio: 0.006,
            ChangeDriven: true),
        _ => new OcrProcessingOptions(
            Balanced,
            SampleIntervalMilliseconds: 250,
            SafetyRefreshMilliseconds: 8000,
            MaximumInputWidth: 1080,
            ChangeThresholdRatio: 0.015,
            ChangeDriven: true),
    };

    private static int TryReadMilliseconds(
        IReadOnlyDictionary<string, string> parameters,
        string key,
        int fallback,
        int minimum,
        int maximum) => parameters.TryGetValue(key, out var value)
        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, minimum, maximum)
            : fallback;
}

public sealed record OcrProcessingOptions(
    string Profile,
    int SampleIntervalMilliseconds,
    int SafetyRefreshMilliseconds,
    int MaximumInputWidth,
    double ChangeThresholdRatio,
    bool ChangeDriven)
{
    public int MaximumReuseFrames => Math.Max(
        1,
        SafetyRefreshMilliseconds / Math.Max(1, SampleIntervalMilliseconds) - 1);
}
