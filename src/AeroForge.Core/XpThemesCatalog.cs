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

    /// <summary>
    /// Control Panel Personalization (themecpl.dll) only applies [VisualStyles] Path=
    /// from .theme files when the .msstyles resides under %SystemRoot%\Resources\Themes\.
    /// </summary>
    public static string SystemThemesMirrorDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "Resources", "Themes", "WinMimXP");

    public static Plan BuildPlan(XpThemePack pack, string stagedRoot, bool? russianOverride = null, bool useSystemThemesMirror = false)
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
            string stylePath = useSystemThemesMirror
                ? @"%ResourceDir%\Themes\WinMimXP\" + styleRel.Replace('/', '\\')
                : SafePath.Under(pack.DirectoryPath, styleRel);
            string displayName = DisplayNameFor(stem, russian);
            string content = RenderThemeFile(displayName, stylePath, pack, stagedRoot);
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
        if (stem == "homestead" || color == "homestead") return RetroBarHost.XpOliveThemeName;
        if (stem == "metallic" || color == "metallic") return RetroBarHost.XpSilverThemeName;
        return RetroBarHost.XpBlueThemeName;
    }

    public static string DetectOpenShellVariation(string? stylePath, string? colorStyle)
    {
        string stem = string.IsNullOrWhiteSpace(stylePath) ? "" : Path.GetFileNameWithoutExtension(stylePath).ToLowerInvariant();
        string color = (colorStyle ?? "").ToLowerInvariant();
        if (stem == "homestead" || color == "homestead") return "Olive Green";
        if (stem == "metallic" || color == "metallic") return "Silver";
        return "";
    }

    public static bool IsStyleFromPack(XpThemePack pack, string stylePath) =>
        IsManagedXpVisualStyle(stylePath, pack, requireExists: true);

    /// <summary>
    /// Returns true when <paramref name="stylePath"/> points to a WinMim-managed Windows XP visual style
    /// (inside the active pack, %SystemRoot%\Resources\Themes\WinMimXP, %ProgramData%\WinMim\Packs\WindowsXP,
    /// %LOCALAPPDATA%\WinMim\Packs\WindowsXP, or staged Classic95\XP). Works during recovery even when
    /// content/pack metadata is unavailable or mirrored files were already cleaned up.
    /// </summary>
    public static bool IsManagedXpVisualStyle(string? stylePath, XpThemePack? pack = null, bool requireExists = true)
    {
        if (string.IsNullOrWhiteSpace(stylePath)) return false;
        string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(stylePath));
        if (!full.EndsWith(".msstyles", StringComparison.OrdinalIgnoreCase))
            return false;
        if (requireExists && !File.Exists(full))
            return false;

        static bool UnderRoot(string candidate, string root)
        {
            string normalized = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return candidate.StartsWith(normalized, StringComparison.OrdinalIgnoreCase);
        }

        if (pack is not null && UnderRoot(full, pack.DirectoryPath))
            return true;
        if (UnderRoot(full, SystemThemesMirrorDirectory))
            return true;
        if (pack is null)
        {
            string localPacks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMim", "Packs", "WindowsXP");
            string stagedXp = Path.Combine(Classic95Setup.Data, "Classic95", "XP");
            if (UnderRoot(full, XpThemePack.UserAssets) || UnderRoot(full, localPacks) || UnderRoot(full, stagedXp))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns true for desktop settings that Windows themecpl.dll, Explorer, or Open-Shell
    /// legitimately rewrite while XP mode is active (switching Blue/Olive/Silver, toggling view modes,
    /// opening Explorer toolbars, or resizing desktop icons). Accepting these during XP Restore prevents
    /// false third-party Conflict errors.
    /// </summary>
    public static bool IsThemeSwitchManagedChange(Change change)
    {
        if (change.Kind is ChangeKind.XpAppearance or ChangeKind.ClassicAppearance or ChangeKind.Wallpaper)
            return true;
        if (change.Kind != ChangeKind.Registry)
            return false;
        string target = change.Target;
        if (target.Equals(Classic95Profile.ColorsKey, StringComparison.OrdinalIgnoreCase)
            || target.Equals(Classic95Profile.MetricsKey, StringComparison.OrdinalIgnoreCase)
            || target.Equals(@"HKCU\Control Panel\Cursors", StringComparison.OrdinalIgnoreCase)
            || target.Equals(@"HKCU\Control Panel\Desktop", StringComparison.OrdinalIgnoreCase)
            || target.Equals(DesktopRegistryPolicy.Dwm, StringComparison.OrdinalIgnoreCase)
            || target.StartsWith(@"HKCU\AppEvents\Schemes\", StringComparison.OrdinalIgnoreCase)
            || (target.StartsWith(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\", StringComparison.OrdinalIgnoreCase)
                && target.EndsWith(@"\DefaultIcon", StringComparison.OrdinalIgnoreCase))
            || (target.StartsWith(@"HKCU\Software\Classes\CLSID\", StringComparison.OrdinalIgnoreCase)
                && target.EndsWith(@"\DefaultIcon", StringComparison.OrdinalIgnoreCase)))
            return true;
        if (target.Equals(DesktopRegistryPolicy.Shell, StringComparison.OrdinalIgnoreCase)
            && change.ValueName is "SkinVariationC2" or "SkinC2" or "SkinOptionsC2" or "MenuStyle")
            return true;
        if (target.Equals(@"HKCU\Software\OpenShell\ClassicExplorer", StringComparison.OrdinalIgnoreCase)
            && change.ValueName.Equals("ShowedToolbar", StringComparison.OrdinalIgnoreCase))
            return true;
        if (target.Equals(@"HKCU\Software\OpenShell\StartMenu", StringComparison.OrdinalIgnoreCase)
            && change.ValueName.Equals("ShowedStyle2", StringComparison.OrdinalIgnoreCase))
            return true;
        if (target.Equals(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Modules\GlobalSettings\Sizer", StringComparison.OrdinalIgnoreCase)
            && change.ValueName.Equals("PageSpaceControlSizer", StringComparison.OrdinalIgnoreCase))
            return true;
        if (target.Equals(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\ControlPanel", StringComparison.OrdinalIgnoreCase)
            && change.ValueName is "AllItemsIconView" or "StartupPage")
            return true;
        if (target.Equals(@"HKCU\Software\Microsoft\Windows\Shell\Bags\1\Desktop", StringComparison.OrdinalIgnoreCase)
            && change.ValueName.Equals("IconSize", StringComparison.OrdinalIgnoreCase))
            return true;
        if (target.Equals(DesktopRegistryPolicy.Advanced, StringComparison.OrdinalIgnoreCase)
            && change.ValueName is "ShowStatusBar" or "AlwaysShowMenus" or "NavPaneExpandToCurrentFolder"
                or "AutoCheckSelect" or "TaskbarSmallIcons" or "TaskbarGlomLevel" or "MMTaskbarGlomLevel"
                or "ListviewShadow" or "ShowTaskViewButton" or "TaskbarSizeMove" or "DisablePreviewDesktop")
            return true;
        if (target.Equals(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", StringComparison.OrdinalIgnoreCase)
            && change.ValueName is "EnableTransparency" or "AppsUseLightTheme" or "SystemUsesLightTheme")
            return true;
        return false;
    }

    private static string RenderThemeFile(string displayName, string stylePath, XpThemePack pack, string stagedRoot)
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
                sb.AppendLine($"{key}={SafePath.Under(stagedRoot, "Assets/" + iconRel)},0");
                sb.AppendLine();
            }
        }
        if (pack.Manifest.Icons.TryGetValue("recycle-full", out string? fullBin)
            && pack.Manifest.Icons.TryGetValue("recycle-empty", out string? emptyBin))
        {
            sb.AppendLine("[CLSID\\{645FF040-5081-101B-9F08-00AA002F954E}\\DefaultIcon]");
            sb.AppendLine($"Full={SafePath.Under(stagedRoot, "Assets/" + fullBin)},0");
            sb.AppendLine($"Empty={SafePath.Under(stagedRoot, "Assets/" + emptyBin)},0");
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
        sb.AppendLine("Path=" + stylePath);
        sb.AppendLine("ColorStyle=" + (string.IsNullOrWhiteSpace(pack.Manifest.Color) ? "NormalColor" : pack.Manifest.Color));
        sb.AppendLine("Size=" + (string.IsNullOrWhiteSpace(pack.Manifest.Size) ? "NormalSize" : pack.Manifest.Size));
        sb.AppendLine("AutoColorization=0");
        sb.AppendLine();

        sb.AppendLine("[MasterThemeSelector]");
        sb.AppendLine("MTSM=RJSPBS");
        return sb.ToString();
    }
}

/// <summary>
/// Elevated WAL-journaled mirror of verified resource-only XP visual style files (.msstyles,
/// shellstyle.dll, .mui) into %SystemRoot%\Resources\Themes\WinMimXP so Control Panel Personalization
/// (themecpl.dll) can switch natively between Blue, Olive Green, and Silver with one click.
/// </summary>
[SupportedOSPlatform("windows")]
public static class XpSystemThemesMirror
{
    public static string StateDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "WinMim", "XpThemesMirrorState");

    public static bool HasRecoveryWork => HasRecoveryWorkIn(StateDirectory, XpThemesCatalog.SystemThemesMirrorDirectory);

    internal static bool HasRecoveryWorkIn(string stateDirectory, string targetDirectory) =>
        Directory.Exists(stateDirectory)
        && new TransactionManager(new WindowsBackend(targetDirectory), stateDirectory)
            .History(false).Any(receipt => receipt.Status != "RolledBack");

    public static Plan BuildPlan(XpThemePack pack)
    {
        var plan = new Plan
        {
            ProfileId = "xp-system-themes-mirror",
            ProfileName = "Визуальные стили Windows XP в Resources\\Themes",
            Exclusive = true
        };
        foreach (var file in pack.Manifest.Files)
        {
            if (file.Name.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase))
                continue;
            string ext = Path.GetExtension(file.Name).ToLowerInvariant();
            if (ext is not (".msstyles" or ".dll" or ".mui"))
                continue;
            byte[] bytes = pack.GetVerifiedFileBytes(file.Name);
            XpThemePack.ValidateResourcePe(bytes);
            plan.Changes.Add(new Change
            {
                Kind = ChangeKind.File,
                Target = file.Name,
                Content = bytes,
                Description = "Стиль Windows XP для Панели управления: " + file.Name
            });
        }
        return plan;
    }

    public static Receipt Apply(string manifestPath, string? targetDirectory = null, string? stateDirectory = null)
    {
        var pack = XpThemePack.ReadPersonalManifest(manifestPath);
        string dest = Path.GetFullPath(targetDirectory ?? XpThemesCatalog.SystemThemesMirrorDirectory);
        string state = Path.GetFullPath(stateDirectory ?? StateDirectory);
        Directory.CreateDirectory(dest);
        XpThemePack.EnsureDwmReadableDirectory(dest);
        var manager = new TransactionManager(new WindowsBackend(dest), state);
        return manager.Apply(BuildPlan(pack), allowProfileUpdate: true);
    }

    public static void Restore(string? targetDirectory = null, string? stateDirectory = null)
    {
        string dest = Path.GetFullPath(targetDirectory ?? XpThemesCatalog.SystemThemesMirrorDirectory);
        string state = Path.GetFullPath(stateDirectory ?? StateDirectory);
        if (!HasRecoveryWorkIn(state, dest)) return;
        var manager = new TransactionManager(new WindowsBackend(dest), state);
        manager.RollbackOwned();
        new WindowsBackend(dest).CleanupRetiredModules();
        TryDeleteEmptyTree(dest);
    }

    private static void TryDeleteEmptyTree(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (string sub in Directory.GetDirectories(directory))
            TryDeleteEmptyTree(sub);
        if (Directory.GetFiles(directory).Length == 0 && Directory.GetDirectories(directory).Length == 0)
            try { Directory.Delete(directory); } catch { }
    }
}
