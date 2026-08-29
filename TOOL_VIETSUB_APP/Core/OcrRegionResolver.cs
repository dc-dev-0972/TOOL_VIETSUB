using System.Globalization;

namespace TOOL_VIETSUB_APP.Core;

public static class OcrRegionResolver
{
    public const double MinimumWidth = 0.05;
    public const double MinimumHeight = 0.04;

    public const string ParameterX = "ocrRegionX";
    public const string ParameterY = "ocrRegionY";
    public const string ParameterWidth = "ocrRegionWidth";
    public const string ParameterHeight = "ocrRegionHeight";

    public static OcrRegionSettings Normalize(OcrRegionSettings? region, double legacyCropTopRatio = 0.60)
    {
        var fallbackTop = double.IsFinite(legacyCropTopRatio)
            ? Math.Clamp(legacyCropTopRatio, 0, 0.90)
            : 0.60;
        var candidate = region ?? new OcrRegionSettings
        {
            X = 0,
            Y = fallbackTop,
            Width = 1,
            Height = 1 - fallbackTop,
        };

        if (!IsValid(candidate))
        {
            return new OcrRegionSettings
            {
                X = 0,
                Y = fallbackTop,
                Width = 1,
                Height = 1 - fallbackTop,
            };
        }

        return new OcrRegionSettings
        {
            X = candidate.X,
            Y = candidate.Y,
            Width = candidate.Width,
            Height = candidate.Height,
        };
    }

    public static bool IsValid(OcrRegionSettings? region) => region is not null
        && double.IsFinite(region.X)
        && double.IsFinite(region.Y)
        && double.IsFinite(region.Width)
        && double.IsFinite(region.Height)
        && region.X >= 0
        && region.Y >= 0
        && region.Width >= MinimumWidth
        && region.Height >= MinimumHeight
        && region.X + region.Width <= 1.000001
        && region.Y + region.Height <= 1.000001;

    public static void WriteJobParameters(
        IDictionary<string, string> parameters,
        OcrRegionSettings region)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var normalized = Normalize(region);
        parameters[ParameterX] = Format(normalized.X);
        parameters[ParameterY] = Format(normalized.Y);
        parameters[ParameterWidth] = Format(normalized.Width);
        parameters[ParameterHeight] = Format(normalized.Height);
    }

    public static OcrRegionSettings ResolveForJob(LocalJob job, ProjectSettings settings)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(settings);
        if (TryRead(job.Parameters, out var region))
        {
            return region;
        }

        // Jobs created before selectable OCR regions existed must keep their
        // original legacy bottom crop when resumed. New jobs always snapshot
        // all four coordinates into Parameters.
        return Normalize(null, settings.OcrCropTopRatio);
    }

    internal static bool TryRead(
        IReadOnlyDictionary<string, string> parameters,
        out OcrRegionSettings region)
    {
        region = new OcrRegionSettings();
        if (!TryParse(parameters, ParameterX, out var x)
            || !TryParse(parameters, ParameterY, out var y)
            || !TryParse(parameters, ParameterWidth, out var width)
            || !TryParse(parameters, ParameterHeight, out var height))
        {
            return false;
        }

        var candidate = new OcrRegionSettings
        {
            X = x,
            Y = y,
            Width = width,
            Height = height,
        };
        if (!IsValid(candidate))
        {
            return false;
        }

        region = candidate;
        return true;
    }

    private static bool TryParse(
        IReadOnlyDictionary<string, string> parameters,
        string key,
        out double value)
    {
        value = 0;
        return parameters.TryGetValue(key, out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    private static string Format(double value) =>
        value.ToString("0.######", CultureInfo.InvariantCulture);
}
