using System.Runtime.Versioning;
using System.Text;

namespace AeroForge.Core;

/// <summary>
/// Registers Windows XP visual styles from the active XP pack as standard Windows
/// .theme files in %LOCALAPPDATA%\Microsoft\Windows\Themes so users can switch
/// between Blue, Olive Green, Silver, and other XP styles directly in Control Panel.
/// </summary>
[SupportedOSPlatform("windows")]
public static class XpThemesCatalog
{
    public static string UserThemesDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows", "Themes");

    public static Plan BuildPlan(XpThemePack pack, string stagedRoot, bool? russianOverride = null)
    {
        bool russian = russianOverride ?? !UiText.Language.Equals("en", StringComparison.OrdinalIgnoreCase);
        var plan = new Plan
        {
            ProfileId = "xp-control-panel-themes",
            ProfileName = russian ? "Темы Windows XP в Панели управления" : "Windows XP Control Panel themes",
            Exclusive = true
        };

        var styles = pack.Manifest.Files
            .Select(file => file.Name)
            .Where(name => name.EndsWith(".msstyles", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (string styleRel in styles)
        {
            string stem = Path.GetFileNameWithoutExtension(styleRel);
            string safeStem = new string(stem.Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_').ToArray());
            if (safeStem.Length == 0) safeStem = "Style";
            string fileName = $"WinMim-XP-{safeStem}.theme";
            string styleFullPath = SafePath.Under(pack.DirectoryPath, styleRel);
            string displayName = DisplayNameFor(stem, russian);
            string content = RenderThemeFile(displayName, styleFullPath, pack, stagedRoot);
            plan.Changes.Add(new Change
            {
                Kind = ChangeKind.File,
                Target = fileName,
                Content = [..Encoding.Unicode.GetPreamble(), ..Encoding.Unicode.GetBytes(content)],
                Description = (russian ? "Тема XP в Панели управления: " : "XP Control Panel theme: ") + displayName
            });
        }

        return plan;
    }

    public static string DisplayNameFor(string styleStem, bool russian) => styleStem.ToLowerInvariant() switch
    {
        "luna" or "luna10" or "normalcolor" => russian ? "Windows XP (Синяя)" : "Windows XP (Blue)",
        "homestead" => russian ? "Windows XP (Оливковая)" : "Windows XP (Olive Green)",
        "metallic" => russian ? "Windows XP (Серебристая)" : "Windows XP (Silver)",
        "royale" => "Windows XP (Royale)",
        "royalenoir" or "royale_noir" => "Windows XP (Royale Noir)",
        "zune" => "Windows XP (Zune)",
        "embedded" => "Windows XP (Embedded)",
        _ => $"Windows XP ({styleStem})"
    };

    public static string DetectRetroBarTheme(string? stylePath, string? colorStyle)
    {
        string stem = string.IsNullOrWhiteSpace(stylePath) ? "" : Path.GetFileNameWithoutExtension(stylePath).ToLowerInvariant();
        string color = (colorStyle ?? "").ToLowerInvariant();
        if (stem == "homestead" || color == "homestead") return "Windows XP Olive Green";
        if (stem == "metallic" || color == "metallic") return "Windows XP Silver";
        return "Windows XP Blue";
    }

    public static bool IsStyleFromPack(XpThemePack pack, string stylePath)
    {
        if (string.IsNullOrWhiteSpace(stylePath)) return false;
        string full = Path.GetFullPath(stylePath);
        string root = Path.GetFullPath(pack.DirectoryPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            && full.EndsWith(".msstyles", StringComparison.OrdinalIgnoreCase)
            && File.Exists(full);
    }

    private static string RenderThemeFile(string displayName, string styleFullPath, XpThemePack pack, string stagedRoot)
    {
        var sb = new StringBuilder();
        sb.AppendLine("; Registered by WinMim for Windows Control Panel Personalization");
        sb.AppendLine("[Theme]");
        sb.AppendLine("DisplayName=" + displayName);
        sb.AppendLine();

        var desktopIcons = new (string Clsid, string Role, string Key)[]
        {
            ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "computer", "DefaultValue"),
            ("{59031A47-3F72-44A7-89C5-5595FE6B30EE}", "documents", "DefaultValue"),
            ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "network", "DefaultValue"),
        };
        foreach (var (clsid, role, key) in desktopIcons)
        {
            if (pack.Manifest.Icons.TryGetValue(role, out string? iconRel))
            {
                sb.AppendLine($"[CLSID\\{clsid}\\DefaultIcon]");
                sb.AppendLine($"{key}={SafePath.Under(stagedRoot, "XP/" + iconRel)},0");
                sb.AppendLine();
            }
        }
        if (pack.Manifest.Icons.TryGetValue("recycle-full", out string? fullBin)
            && pack.Manifest.Icons.TryGetValue("recycle-empty", out string? emptyBin))
        {
            sb.AppendLine("[CLSID\\{645FF040-5081-101B-9F08-00AA002F954E}\\DefaultIcon]");
            sb.AppendLine($"Full={SafePath.Under(stagedRoot, "XP/" + fullBin)},0");
            sb.AppendLine($"Empty={SafePath.Under(stagedRoot, "XP/" + emptyBin)},0");
            sb.AppendLine();
        }

        sb.AppendLine("[Control Panel\\Desktop]");
        if (pack.Manifest.Wallpaper is string wallpaper)
            sb.AppendLine("Wallpaper=" + SafePath.Under(stagedRoot, "XP/" + wallpaper));
        else
            sb.AppendLine("Wallpaper=");
        sb.AppendLine("TileWallpaper=0");
        sb.AppendLine("WallpaperStyle=10");
        sb.AppendLine();

        if (pack.Manifest.Cursors.Count > 0)
        {
            sb.AppendLine("[Control Panel\\Cursors]");
            foreach (var pair in pack.Manifest.Cursors.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                sb.AppendLine($"{pair.Key}={SafePath.Under(stagedRoot, "XP/" + pair.Value)}");
            sb.AppendLine("DefaultValue=Windows XP");
            sb.AppendLine();
        }

        sb.AppendLine("[VisualStyles]");
        sb.AppendLine("Path=" + styleFullPath);
        sb.AppendLine("ColorStyle=" + (string.IsNullOrWhiteSpace(pack.Manifest.Color) ? "NormalColor" : pack.Manifest.Color));
        sb.AppendLine("Size=" + (string.IsNullOrWhiteSpace(pack.Manifest.Size) ? "NormalSize" : pack.Manifest.Size));
        sb.AppendLine("AutoColorization=0");
        sb.AppendLine();

        sb.AppendLine("[MasterThemeSelector]");
        sb.AppendLine("MTSM=RJSPBS");
        return sb.ToString();
    }
}
