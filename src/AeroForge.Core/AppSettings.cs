using System.Text.Json;

namespace AeroForge.Core;

public sealed record AppSettingsData(
    bool DisclaimerAccepted = false,
    DateTimeOffset? DisclaimerAcceptedAt = null,
    string? DisclaimerAcceptedVersion = null);

public static class AppSettings
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AeroForge", "app-settings.json");

    public static AppSettingsData Load(string? path = null)
    {
        string target = path ?? DefaultPath;
        try
        {
            if (!File.Exists(target))
                return new AppSettingsData();
            return JsonFile.Read<AppSettingsData>(target) ?? new AppSettingsData();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return new AppSettingsData();
        }
    }

    public static void Save(AppSettingsData data, string? path = null)
    {
        string target = path ?? DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        JsonFile.Write(target, data);
    }

    public static bool IsDisclaimerAccepted(string? path = null) => Load(path).DisclaimerAccepted;

    public static void MarkDisclaimerAccepted(string? path = null, string? version = null)
    {
        string ver = version ?? typeof(AppSettings).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        Save(new AppSettingsData(true, DateTimeOffset.UtcNow, ver), path);
    }
}
