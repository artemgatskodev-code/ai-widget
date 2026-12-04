using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace AiWidget.Core.Updates;

/// <summary>
/// A release version as the tags and the build carry it: "v1.2.3", "1.2.3", "1.2.3-beta", "1.2.3+commit".
/// Numbers compare as numbers (1.10 &gt; 1.9); a prerelease sorts before its release (1.2.3-beta &lt; 1.2.3).
/// </summary>
public sealed partial record ReleaseVersion(int Major, int Minor, int Patch, int Revision, string? Prerelease)
    : IComparable<ReleaseVersion>
{
    [GeneratedRegex(@"^v?(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:-([0-9A-Za-z.-]+))?(?:\+.*)?$")]
    private static partial Regex Pattern();

    /// <summary>Plain builds are 0.0.0-dev (see Directory.Build.props): they never update themselves.</summary>
    public bool IsDevBuild => Major == 0 && Minor == 0 && Patch == 0 && Revision == 0;

    public static ReleaseVersion? Parse(string? text)
    {
        var m = Pattern().Match(text?.Trim() ?? "");
        if (!m.Success) return null;
        static int Part(Group g) => g.Success ? int.Parse(g.Value) : 0;
        return new ReleaseVersion(Part(m.Groups[1]), Part(m.Groups[2]), Part(m.Groups[3]), Part(m.Groups[4]),
            m.Groups[5].Success ? m.Groups[5].Value : null);
    }

    /// <summary>The version the pack scripts stamped into this build (InformationalVersion, "+commit" dropped).</summary>
    public static ReleaseVersion? Of(Assembly assembly) =>
        Parse(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c == 0) c = Revision.CompareTo(other.Revision);
        if (c != 0) return c;
        if (Prerelease == other.Prerelease) return 0;
        if (Prerelease is null) return 1;
        if (other.Prerelease is null) return -1;
        return string.CompareOrdinal(Prerelease, other.Prerelease);
    }

    public static bool operator >(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) < 0;

    public override string ToString()
    {
        var s = Revision != 0 ? $"{Major}.{Minor}.{Patch}.{Revision}" : $"{Major}.{Minor}.{Patch}";
        return Prerelease is null ? s : $"{s}-{Prerelease}";
    }

    /// <summary>The release asset this machine installs (named by .github/workflows/build.yml), or null if none fits.</summary>
    public static string? AssetName(OSPlatform os, Architecture arch)
    {
        if (os == OSPlatform.Windows && arch == Architecture.X64) return "AiWidget-windows-x64.zip";
        if (os == OSPlatform.OSX && arch == Architecture.Arm64) return "AiWidget-macos-arm64.zip";
        if (os == OSPlatform.OSX && arch == Architecture.X64) return "AiWidget-macos-x64.zip";
        return null;
    }

    public static string? AssetNameForThisMachine() =>
        AssetName(OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsMacOS() ? OSPlatform.OSX : OSPlatform.Linux,
            RuntimeInformation.ProcessArchitecture);
}
