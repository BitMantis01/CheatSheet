using System.Globalization;

namespace CheatSheet.Core.Models;

public readonly record struct AppVersion : IComparable<AppVersion>
{
    private readonly string? _preRelease;

    public AppVersion(int major, int minor, int patch, string? preRelease = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(major);
        ArgumentOutOfRangeException.ThrowIfNegative(minor);
        ArgumentOutOfRangeException.ThrowIfNegative(patch);

        Major = major;
        Minor = minor;
        Patch = patch;
        _preRelease = string.IsNullOrWhiteSpace(preRelease) ? null : preRelease.Trim();
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string PreRelease => _preRelease ?? string.Empty;

    public static bool TryParse(string? raw, out AppVersion version)
    {
        version = default;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        if (span.Length > 0 && (span[0] == 'v' || span[0] == 'V'))
        {
            span = span[1..];
        }

        // SemVer 2.0 build metadata (+...) does not affect version precedence and may contain hyphens.
        int buildMetadataIndex = span.IndexOf('+');
        if (buildMetadataIndex >= 0)
        {
            span = span[..buildMetadataIndex];
        }

        if (span.IsEmpty)
        {
            return false;
        }

        ReadOnlySpan<char> corePart = span;
        string? preRelease = null;

        int preReleaseIndex = span.IndexOf('-');
        if (preReleaseIndex >= 0)
        {
            corePart = span[..preReleaseIndex];
            ReadOnlySpan<char> preReleaseSpan = span[(preReleaseIndex + 1)..];
            if (!IsValidPreRelease(preReleaseSpan))
            {
                return false;
            }

            preRelease = preReleaseSpan.ToString();
        }

        if (!TryParseCoreParts(corePart, out int major, out int minor, out int patch))
        {
            return false;
        }

        version = new AppVersion(major, minor, patch, preRelease);
        return true;
    }

    public int CompareTo(AppVersion other)
    {
        int majorComparison = Major.CompareTo(other.Major);
        if (majorComparison != 0)
        {
            return majorComparison;
        }

        int minorComparison = Minor.CompareTo(other.Minor);
        if (minorComparison != 0)
        {
            return minorComparison;
        }

        int patchComparison = Patch.CompareTo(other.Patch);
        if (patchComparison != 0)
        {
            return patchComparison;
        }

        return ComparePreRelease(PreRelease, other.PreRelease);
    }

    public string ToTagString() =>
        string.IsNullOrEmpty(PreRelease)
            ? $"v{Major}.{Minor}.{Patch}"
            : $"v{Major}.{Minor}.{Patch}-{PreRelease}";

    public override string ToString() =>
        string.IsNullOrEmpty(PreRelease)
            ? $"{Major}.{Minor}.{Patch}"
            : $"{Major}.{Minor}.{Patch}-{PreRelease}";

    public static bool operator <(AppVersion left, AppVersion right) => left.CompareTo(right) < 0;
    public static bool operator <=(AppVersion left, AppVersion right) => left.CompareTo(right) <= 0;
    public static bool operator >(AppVersion left, AppVersion right) => left.CompareTo(right) > 0;
    public static bool operator >=(AppVersion left, AppVersion right) => left.CompareTo(right) >= 0;

    private static bool TryParseCoreParts(ReadOnlySpan<char> corePart, out int major, out int minor, out int patch)
    {
        major = 0;
        minor = 0;
        patch = 0;

        string[] parts = corePart.ToString().Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        if (!TryParseNonNegativeInt(parts[0], out major) ||
            !TryParseNonNegativeInt(parts[1], out minor))
        {
            return false;
        }

        if (parts.Length >= 3 && !TryParseNonNegativeInt(parts[2], out patch))
        {
            return false;
        }

        if (parts.Length == 4 && !TryParseNonNegativeInt(parts[3], out _))
        {
            return false;
        }

        return true;
    }

    private static bool TryParseNonNegativeInt(string segment, out int value) =>
        int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private static bool IsValidPreRelease(ReadOnlySpan<char> preRelease)
    {
        if (preRelease.IsEmpty)
        {
            return false;
        }

        string[] identifiers = preRelease.ToString().Split('.');
        foreach (string identifier in identifiers)
        {
            if (string.IsNullOrWhiteSpace(identifier))
            {
                return false;
            }
        }

        return true;
    }

    private static int ComparePreRelease(string left, string right)
    {
        bool leftIsStable = string.IsNullOrEmpty(left);
        bool rightIsStable = string.IsNullOrEmpty(right);

        if (leftIsStable && rightIsStable)
        {
            return 0;
        }

        if (leftIsStable)
        {
            return 1;
        }

        if (rightIsStable)
        {
            return -1;
        }

        string[] leftIdentifiers = left.Split('.');
        string[] rightIdentifiers = right.Split('.');
        int commonLength = Math.Min(leftIdentifiers.Length, rightIdentifiers.Length);

        for (int i = 0; i < commonLength; i++)
        {
            int comparison = ComparePreReleaseIdentifier(leftIdentifiers[i], rightIdentifiers[i]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return leftIdentifiers.Length.CompareTo(rightIdentifiers.Length);
    }

    private static int ComparePreReleaseIdentifier(string left, string right)
    {
        bool leftIsNumeric = ulong.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out ulong leftNumber);
        bool rightIsNumeric = ulong.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out ulong rightNumber);

        if (leftIsNumeric && rightIsNumeric)
        {
            return leftNumber.CompareTo(rightNumber);
        }

        if (leftIsNumeric)
        {
            return -1;
        }

        if (rightIsNumeric)
        {
            return 1;
        }

        return string.CompareOrdinal(left, right);
    }
}
