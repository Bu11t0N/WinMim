using System.Reflection;

namespace AeroForge.Core;

public static class AppBuildInfo
{
    public const string DeveloperBuildChannel = "Developer Build";
    public const string PreviewChannel = "Preview";

    public static Version Version => AppUpdater.CurrentVersion;

    public static string Channel
    {
        get
        {
            string? raw = typeof(AppBuildInfo).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => string.Equals(a.Key, "WinMimChannel", StringComparison.OrdinalIgnoreCase))
                ?.Value;
            return NormalizeChannel(raw);
        }
    }

    public static bool IsDeveloperBuild => string.Equals(Channel, DeveloperBuildChannel, StringComparison.Ordinal);

    public static string ProductTitle => FormatProductTitle(Version, Channel);

    public static string NormalizeChannel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return PreviewChannel;
        string trimmed = raw.Trim();
        if (trimmed.Equals(DeveloperBuildChannel, StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Developer", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Dev", StringComparison.OrdinalIgnoreCase))
            return DeveloperBuildChannel;
        if (trimmed.Equals(PreviewChannel, StringComparison.OrdinalIgnoreCase))
            return PreviewChannel;
        throw new InvalidDataException($"Unsupported WinMim build channel: '{raw}'.");
    }

    public static string FormatProductTitle(Version version, string channel)
    {
        string normalized = NormalizeChannel(channel);
        if (version.Major >= 4)
        {
            return normalized == DeveloperBuildChannel
                ? $"WinMim {version.Major}.{version.Minor} Developer Build {version.Build}"
                : $"WinMim {version.Major}.{version.Minor} {normalized} Build {version.Build}";
        }
        return $"WinMim {version.ToString(3)} {normalized}";
    }

    public static string InstallerFileToken(string channel) =>
        NormalizeChannel(channel) == DeveloperBuildChannel ? "DeveloperBuild" : "Preview";

    public static string FormatInstallerFileName(Version version, string channel) =>
        $"WinMim-{InstallerFileToken(channel)}-{version.ToString(3)}-x64-Setup.exe";
}
