using System.Globalization;

namespace JWinTool.Core.Updates;

/// <summary>
/// A plain <c>X.Y.Z</c> release version, as <c>VERSION</c> declares it and the
/// release tag names it.
/// </summary>
/// <remarks>
/// The same rule as the tag workflow: exactly three dot-separated decimal
/// parts, no leading zeros and no prefix. Keeping it strict means a malformed
/// manifest is reported as a failed check instead of being compared as text.
/// </remarks>
public readonly record struct UpdateVersion(int Major, int Minor, int Patch) : IComparable<UpdateVersion>
{
    public static bool TryParse(string? text, out UpdateVersion version)
    {
        version = default;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var parts = text.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        Span<int> numbers = stackalloc int[3];
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            if (part.Length == 0)
            {
                return false;
            }

            // "01" is a different token from "1"; the release workflow rejects
            // it and so does this parser.
            if (part.Length > 1 && part[0] == '0')
            {
                return false;
            }

            foreach (var character in part)
            {
                if (character is < '0' or > '9')
                {
                    return false;
                }
            }

            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out numbers[index]))
            {
                return false;
            }
        }

        version = new UpdateVersion(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    /// <summary>
    /// The version an <c>InformationalVersion</c> stands for: the SDK appends
    /// <c>+&lt;git sha&gt;</c> inside a repository, and the installer's own
    /// version already trims that off, so the check has to as well.
    /// </summary>
    public static string ReadCurrent(string? informationalVersion)
    {
        if (string.IsNullOrEmpty(informationalVersion))
        {
            return "";
        }

        var cut = informationalVersion.IndexOf('+');
        return cut < 0 ? informationalVersion : informationalVersion[..cut];
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    public int CompareTo(UpdateVersion other)
    {
        var major = Major.CompareTo(other.Major);
        if (major != 0)
        {
            return major;
        }

        var minor = Minor.CompareTo(other.Minor);
        return minor != 0 ? minor : Patch.CompareTo(other.Patch);
    }

    public static bool operator >(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) > 0;

    public static bool operator <(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) < 0;

    public static bool operator >=(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) >= 0;

    public static bool operator <=(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) <= 0;
}
