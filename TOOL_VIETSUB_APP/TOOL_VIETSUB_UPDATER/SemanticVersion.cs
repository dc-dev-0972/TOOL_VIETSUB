using System.Globalization;

namespace TOOL_VIETSUB_APP.TOOL_VIETSUB_UPDATER;

public sealed class SemanticVersion : IComparable<SemanticVersion>
{
    private SemanticVersion(int major, int minor, int patch, IReadOnlyList<string> prerelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = prerelease;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    public IReadOnlyList<string> Prerelease { get; }

    public static SemanticVersion Parse(string value)
    {
        if (!TryParse(value, out var version))
        {
            throw new FormatException($"Invalid semantic version '{value}'.");
        }

        return version;
    }

    public static bool TryParse(string? value, out SemanticVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var withoutMetadata = value.Trim().Split('+', 2)[0];
        var versionParts = withoutMetadata.Split('-', 2);
        var numbers = versionParts[0].Split('.');
        var minor = 0;
        var patch = 0;
        if (numbers.Length is < 1 or > 3
            || !TryNumber(numbers[0], out var major)
            || (numbers.Length > 1 && !TryNumber(numbers[1], out minor))
            || (numbers.Length > 2 && !TryNumber(numbers[2], out patch)))
        {
            return false;
        }

        var prerelease = versionParts.Length == 2
            ? versionParts[1].Split('.', StringSplitOptions.RemoveEmptyEntries)
            : [];
        if (versionParts.Length == 2
            && (prerelease.Length == 0
                || prerelease.Any(part => part.Any(character =>
                    !char.IsAsciiLetterOrDigit(character) && character != '-')
                    || (part.Length > 1 && part.All(char.IsAsciiDigit) && part[0] == '0'))))
        {
            return false;
        }

        version = new SemanticVersion(
            major,
            numbers.Length > 1 ? minor : 0,
            numbers.Length > 2 ? patch : 0,
            prerelease);
        return true;
    }

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var coreComparison = Major.CompareTo(other.Major);
        if (coreComparison == 0) coreComparison = Minor.CompareTo(other.Minor);
        if (coreComparison == 0) coreComparison = Patch.CompareTo(other.Patch);
        if (coreComparison != 0) return coreComparison;

        if (Prerelease.Count == 0) return other.Prerelease.Count == 0 ? 0 : 1;
        if (other.Prerelease.Count == 0) return -1;

        for (var index = 0; index < Math.Max(Prerelease.Count, other.Prerelease.Count); index++)
        {
            if (index >= Prerelease.Count) return -1;
            if (index >= other.Prerelease.Count) return 1;

            var leftNumeric = Prerelease[index].All(char.IsAsciiDigit);
            var rightNumeric = other.Prerelease[index].All(char.IsAsciiDigit);
            int comparison;
            if (leftNumeric && rightNumeric)
            {
                comparison = Prerelease[index].Length.CompareTo(other.Prerelease[index].Length);
                if (comparison == 0)
                {
                    comparison = string.Compare(
                        Prerelease[index],
                        other.Prerelease[index],
                        StringComparison.Ordinal);
                }
            }
            else
            {
                comparison = leftNumeric
                    ? -1
                    : rightNumeric
                        ? 1
                        : string.Compare(Prerelease[index], other.Prerelease[index], StringComparison.Ordinal);
            }
            if (comparison != 0) return comparison;
        }

        return 0;
    }

    private static bool TryNumber(string value, out int number) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number)
        && number >= 0
        && (value.Length == 1 || value[0] != '0');
}
