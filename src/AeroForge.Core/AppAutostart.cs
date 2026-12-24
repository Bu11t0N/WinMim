using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AeroForge.Core;

[SupportedOSPlatform("windows")]
public static class AppAutostart
{
    public const string DefaultRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Distinct from "AeroForge", which launches --resume-shell for active themes.
    public const string ValueName = "WinMimApp";

    public static string? ReadCommand(string? registrySubKey = null)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(registrySubKey ?? DefaultRunKey);
            return key?.GetValue(ValueName) as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public static bool IsEnabled(string? registrySubKey = null) =>
        !string.IsNullOrWhiteSpace(ReadCommand(registrySubKey));

    public static void SetEnabled(bool enabled, string? executablePath = null, string? registrySubKey = null)
    {
        string subKey = registrySubKey ?? DefaultRunKey;
        if (!enabled)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(subKey, writable: true);
            existing?.DeleteValue(ValueName, throwOnMissingValue: false);
            WinMimLog.Info("Autostart", $"Disabled WinMim app autostart ({subKey}\\{ValueName}).");
            return;
        }

        string exe = Path.GetFullPath(executablePath ?? Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine WinMim executable path."));
        using var key = Registry.CurrentUser.CreateSubKey(subKey, writable: true);
        key.SetValue(ValueName, $"\"{exe}\"", RegistryValueKind.String);
        WinMimLog.Info("Autostart", $"Enabled WinMim app autostart: \"{exe}\" ({subKey}\\{ValueName}).");
    }
}
