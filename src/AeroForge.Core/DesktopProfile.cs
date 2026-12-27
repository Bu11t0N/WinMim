using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace AeroForge.Core;

public static class DesktopRegistryPolicy
{
    public const string Shell = @"HKCU\Software\OpenShell\StartMenu\Settings";
    public const string Explorer = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer";
    public const string Advanced = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string Dwm = @"HKCU\Software\Microsoft\Windows\DWM";
    public const string Libraries = @"HKCU\Software\Classes\CLSID\{031E4825-7B94-4DC3-B131-E946B44C8DD5}";
    public const string Computer = @"HKCU\Software\Classes\CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    public const string Favorites = @"HKCU\Software\Classes\CLSID\{323CA680-C24D-4099-B94D-446DD2D7249E}";
    public const string QuickAccess = @"HKCU\Software\Classes\CLSID\{679f85cb-0220-4080-b29b-5540cc05aab6}";
    public const string FavoritesNamespace = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace\{323CA680-C24D-4099-B94D-446DD2D7249E}";
    public const string HiddenDesktopIcons = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";
    public const string ClassicExplorerToolbarExt = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Ext\Settings\{553891B7-A0D5-4526-BE18-D3CE461D6310}";
    public const string ClassicExplorerBhoExt = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Ext\Settings\{449D0D6E-2412-4E61-B68F-1CB625CD9E52}";
    public const string LangBar = @"HKCU\Software\Microsoft\CTF\LangBar";
    private static readonly Dictionary<string, HashSet<string>> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [Shell] = Names("MenuStyle EnableStartButton MouseClick WinKey CustomTaskbar TaskbarLook TaskbarOpacity TaskbarColor TaskbarTextColor TaskbarTileH TaskbarTileV SkipMetro ShowNextToTaskbar SkinW7 SkinOptionsW7 TaskbarTexture TaskbarBordersV StartButtonType StartButtonPath StartButtonSize ProgramsWidth MinMainHeight GlassOverride EnableGlass GlassColor GlassOpacity SearchInternet HighlightNew HighlightNewApps StartScreenShortcut PinnedPrograms PinnedItemsPath MenuItems7 RecentMetroApps AutoStart"),
        [@"HKCU\Software\OpenShell\StartMenu"] = Names("ShowedStyle2"),
        [@"HKCU\Software\OpenShell\ClassicExplorer"] = Names("ShowedToolbar"),
        [@"HKCU\Software\OpenShell\ClassicExplorer\Settings"] = Names("ToolbarItems BigButtons SameSizeButtons ToolbarListMode ShowCaption ShowIcon ShowStatusBar ReplaceFileUI TreeStyle NavigationPaneStyle ShowUpButton NoInitialToolbar"),
        [ClassicExplorerToolbarExt] = Names("Flags"),
        [ClassicExplorerBhoExt] = Names("Flags"),
        [LangBar] = Names("ShowStatus ExtraIconsOnMinimized Label"),
        [Explorer] = Names("AltTabSettings"),
        [Advanced] = Names("TaskbarSmallIcons ShowTaskViewButton TaskbarGlomLevel MMTaskbarGlomLevel ShowStatusBar TaskbarSizeMove DisablePreviewDesktop NavPaneExpandToCurrentFolder LaunchTo"),
        [@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize"] = Names("StartupDelayInMSec"),
        // Kept only for rollback compatibility with 0.3.3 journals; HKCU\...\Policies\Explorer is ACL-protected for standard users,
        // so HideSCAMeetNow is written exclusively via elevated MachineSeven (HKLM\...\Policies\Explorer).
        [@"HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer"] = Names("HideSCAMeetNow"),
        [Libraries] = Names("System.IsPinnedToNameSpaceTree SortOrderIndex"),
        [FavoritesNamespace] = new(StringComparer.OrdinalIgnoreCase){""},
        [HiddenDesktopIcons] = Names("{323CA680-C24D-4099-B94D-446DD2D7249E} {20D04FE0-3AEA-1069-A2D8-08002B30309D} {59031A47-3F72-44A7-89C5-5595FE6B30EE} {F02C1A0D-BE21-4350-88B0-7367FC96EF3C}"),
        [Computer] = Names("LocalizedString"),
        [Favorites] = Names("System.IsPinnedToNameSpaceTree SortOrderIndex"),
        [QuickAccess] = Names("System.IsPinnedToNameSpaceTree"),
        [@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search"] = Names("SearchboxTaskbarMode"),
        [Advanced + @"\People"] = Names("PeopleBand"),
        [@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"] = Names("EnableTransparency AppsUseLightTheme SystemUsesLightTheme"),
        [@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes"] = Names("CurrentTheme"),
        [@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\ControlPanel"] = Names("AllItemsIconView StartupPage"),
        [@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Modules\GlobalSettings\Sizer"] = Names("PageSpaceControlSizer"),
        [@"HKCU\Software\Microsoft\Windows\Shell\Bags\1\Desktop"] = Names("IconSize"),
        [@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run"] = Names("AeroForge"),
        [Dwm] = Names("GlassType CaptionButtons RoundRectRadius TextGlowMode BlurDeviation GlassOpacity GlassOverrideAccent ColorizationGlassReflectionIntensity ColorizationGlassReflectionParallaxIntensity ColorizationColor ColorizationAfterglow ColorizationColorBalance ColorizationAfterglowBalance ColorizationBlurBalance ColorizationColorBalanceOverride ColorizationAfterglowBalanceOverride ColorizationBlurBalanceOverride ColorizationOpaqueBlend ColorPrevalence EnableWindowColorization DisableModernBorders DisableGlassOnBattery ColorizationColorCaption")
    };
    private static HashSet<string> Names(string text) => new(text.Split(' '), StringComparer.OrdinalIgnoreCase);
    public static bool Allows(Change change) => change.Kind == ChangeKind.Registry
        && (Allowed.TryGetValue(change.Target, out var names) && names.Contains(change.ValueName) || DesktopIconOverrides.Allows(change) || SevenSounds.Allows(change) || Classic95Profile.Allows(change) || XpDesktopResources.Allows(change));
}

public sealed record VisualStyleState(string Path, string Color = "NormalColor", string Size = "NormalSize")
{
    public string Encode() => System.Text.Json.JsonSerializer.Serialize(new VisualStyleState(
        System.IO.Path.GetFullPath(Path).ToUpperInvariant(), Color.ToUpperInvariant(), Size.ToUpperInvariant()));
    public static VisualStyleState Decode(string value) => System.Text.Json.JsonSerializer.Deserialize<VisualStyleState>(value)
        ?? throw new InvalidDataException("Empty visual style state");
}

public static class DesktopProfile
{
    public static IReadOnlySet<string> LanguageBarIdentities { get; } = new HashSet<string>
    {
        new Change { Kind = ChangeKind.LanguageBar, Target = "Windows.LanguageBar" }.Identity,
        new Change { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.LangBar, ValueName = "ShowStatus" }.Identity,
        new Change { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.LangBar, ValueName = "ExtraIconsOnMinimized" }.Identity,
        new Change { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.LangBar, ValueName = "Label" }.Identity
    };

    public static Plan BuildSeven(string root, string stylePath, string wallpaperPath, string? buttonPath = null, string? hostExecutable = null,TaskbarPreferences? taskbarPreferences=null,string? privateIconPack=null,SevenThemePack? sevenPack=null)
    {
        bool russian = !UiText.Language.Equals("en", StringComparison.OrdinalIgnoreCase);
        var plan = new Plan { ProfileId = "desktop-seven", ProfileName = "Оформление Seven", Exclusive = true };
        plan.Changes.Add(new(){Kind=ChangeKind.RegistryKey,Target=DesktopRegistryPolicy.FavoritesNamespace,ValueKind="RegistryKey",Value="present",Description="Регистрация настоящего Избранного Windows"});
        plan.Changes.Add(new(){Kind=ChangeKind.Registry,Target=DesktopRegistryPolicy.FavoritesNamespace,ValueName="",ValueKind="String",Value="Favorites",Description="Пространство имён Избранного"});
        if(privateIconPack!=null)plan.Changes.AddRange(DesktopIconOverrides.Build(privateIconPack));
        plan.AdoptUserPreferences=DesktopController.UserPreferenceIdentities.ToHashSet();
        plan.PreserveUserPreferences=DesktopProfile.LanguageBarIdentities.ToHashSet();
        string style = Path.GetFullPath(stylePath);
        if (!style.EndsWith(".msstyles", StringComparison.OrdinalIgnoreCase) || !File.Exists(style))
            throw new FileNotFoundException("Не найден внешний визуальный стиль Seven", style);
        void FileAsset(string target, byte[] content) => plan.Changes.Add(new() { Kind = ChangeKind.File, Target = target, Content = content, Description = "Ресурс оформления: " + target });
        void Setting(string key, string name, string value, string kind = "DWord") => plan.Changes.Add(new()
        { Kind = ChangeKind.Registry, Target = key, ValueName = name, Value = value, ValueKind = kind, Description = name });
        void Number(string key, string name, int value) => Setting(key, name, value.ToString(CultureInfo.InvariantCulture));
        byte[] taskbar=TaskbarTexture();
        string taskbarTarget="Assets/taskbar-"+Hashing.Bytes(taskbar)[..12]+".png";
        FileAsset(taskbarTarget,taskbar);
        string wallpaperExtension = Path.GetExtension(wallpaperPath).ToLowerInvariant();
        if (wallpaperExtension is not (".png" or ".jpg" or ".jpeg" or ".bmp")) throw new InvalidDataException("Unsupported wallpaper format");
        string rawWallpaperName = Path.GetFileNameWithoutExtension(wallpaperPath);
        bool safeWallpaperName = rawWallpaperName.Length is > 0 and <= 48 && rawWallpaperName.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        string wallpaperTarget = "Assets/" + (safeWallpaperName ? rawWallpaperName : "wallpaper") + wallpaperExtension;
        byte[] wallpaper = File.ReadAllBytes(wallpaperPath);
        if (wallpaper.Length > 32 * 1024 * 1024) throw new InvalidDataException("Wallpaper exceeds 32 MiB");
        FileAsset(wallpaperTarget, wallpaper);
        if (buttonPath != null)
        {
            byte[] button = File.ReadAllBytes(buttonPath);
            if (button.Length > 4 * 1024 * 1024) throw new InvalidDataException("Start button exceeds 4 MiB");
            FileAsset("Assets/start.png", button);
            Setting(DesktopRegistryPolicy.Shell, "StartButtonType", "CustomButton", "String");
            Setting(DesktopRegistryPolicy.Shell, "StartButtonPath", SafePath.Under(root, "Assets/start.png"), "String");
            Number(DesktopRegistryPolicy.Shell, "StartButtonSize", 54);
        }
        else Setting(DesktopRegistryPolicy.Shell, "StartButtonType", "AeroButton", "String");
        Number(@"HKCU\Software\OpenShell\StartMenu", "ShowedStyle2", 1);
        foreach(var (name,value) in new[]{("MenuStyle","Win7"),("MouseClick","ClassicMenu"),("WinKey","ClassicMenu"),("TaskbarLook","Glass"),("TaskbarTileH","Tile"),("TaskbarTileV","Stretch")})
            Setting(DesktopRegistryPolicy.Shell,name,value,"String");
        foreach (var (name, value) in new (string, int)[] { ("EnableStartButton",1),("CustomTaskbar",1),("TaskbarOpacity",49),("TaskbarColor",0xEED2B0),("TaskbarTextColor",0xFFFFFF),("SkipMetro",1),("ShowNextToTaskbar",1) })
            Number(DesktopRegistryPolicy.Shell, name, value);
        if (OperatingSystem.IsWindows() && OpenShellSkinAdapter.TryAdaptInstalledWin7AeroSkin() is byte[] win7SkinBytes)
        {
            FileAsset("Assets/WinMim-Win7-Aero.skin7", win7SkinBytes);
            string skins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Open-Shell", "Skins");
            string skinPath = SafePath.Under(root, "Assets/WinMim-Win7-Aero.skin7");
            Setting(DesktopRegistryPolicy.Shell, "SkinW7", Path.GetRelativePath(skins, Path.ChangeExtension(skinPath, null)), "String");
        }
        else
        {
            Setting(DesktopRegistryPolicy.Shell, "SkinW7", "Windows Aero", "String");
        }
        Setting(DesktopRegistryPolicy.Shell, "TaskbarTexture", SafePath.Under(root,taskbarTarget), "String");
        Setting(DesktopRegistryPolicy.Shell, "TaskbarBordersV", "2,0", "String");
        Number(DesktopRegistryPolicy.Shell,"ProgramsWidth",50);
        Number(DesktopRegistryPolicy.Shell,"MinMainHeight",21);
        Number(DesktopRegistryPolicy.Shell,"GlassOverride",1);
        Number(DesktopRegistryPolicy.Shell,"EnableGlass",1);
        Number(DesktopRegistryPolicy.Shell,"GlassColor",0x363A42);
        Number(DesktopRegistryPolicy.Shell,"GlassOpacity",64);
        Number(DesktopRegistryPolicy.Shell,"HighlightNew",0);
        Number(DesktopRegistryPolicy.Shell,"HighlightNewApps",0);
        Number(DesktopRegistryPolicy.Shell,"SearchInternet",0);
        Number(DesktopRegistryPolicy.Shell,"StartScreenShortcut",0);
        Number(DesktopRegistryPolicy.Shell,"RecentMetroApps",0);
        Number(DesktopRegistryPolicy.Shell,"AutoStart",1);
        Number(@"HKCU\Software\OpenShell\ClassicExplorer","ShowedToolbar",1);
        foreach (var (name, value) in new (string, int)[] { ("NoInitialToolbar",1),("ShowStatusBar",0),("ShowCaption",0),("ShowIcon",0),("ReplaceFileUI",0) })
            Number(@"HKCU\Software\OpenShell\ClassicExplorer\Settings", name, value);
        // Reversibly hide Open-Shell ClassicExplorer band/BHO in Windows 7 mode without breaking XP mode.
        Number(DesktopRegistryPolicy.ClassicExplorerToolbarExt, "Flags", 1);
        Number(DesktopRegistryPolicy.ClassicExplorerBhoExt, "Flags", 1);
        Setting(DesktopRegistryPolicy.Shell,"MenuItems7",System.Text.Json.JsonSerializer.Serialize(SevenMenuItems(russian)),"MultiString");
        if(OperatingSystem.IsWindows())
        {
            string system=Environment.GetFolderPath(Environment.SpecialFolder.System);
            (string, string)[] pinnedApps = russian
                ? [("Блокнот","notepad.exe"),("Paint","mspaint.exe"),("Ножницы","SnippingTool.exe"),("Таблица символов","charmap.exe"),("Экранная лупа","Magnify.exe")]
                : [("Notepad","notepad.exe"),("Paint","mspaint.exe"),("Snipping Tool","SnippingTool.exe"),("Character Map","charmap.exe"),("Magnifier","Magnify.exe")];
            foreach(var (label,file) in pinnedApps)
            {
                string executable=Path.Combine(system,file);
                if(File.Exists(executable))FileAsset("Pinned/"+label+".lnk",DesktopShortcuts.Create(executable));
            }
            Setting(DesktopRegistryPolicy.Shell,"PinnedPrograms","PinnedItems","String");
            Setting(DesktopRegistryPolicy.Shell,"PinnedItemsPath",SafePath.Under(root,"Pinned"),"String");
        }
        Number(DesktopRegistryPolicy.Advanced,"ShowTaskViewButton",0);
        Number(DesktopRegistryPolicy.Advanced,"LaunchTo",1);
        plan.Changes.AddRange((taskbarPreferences??TaskbarPreferences.LoadSaved(root)).Changes());
        Number(DesktopRegistryPolicy.Advanced,"ShowStatusBar",0);
        Number(DesktopRegistryPolicy.Libraries,"System.IsPinnedToNameSpaceTree",1);
        Number(DesktopRegistryPolicy.Libraries,"SortOrderIndex",66);
        Number(DesktopRegistryPolicy.HiddenDesktopIcons,"{323CA680-C24D-4099-B94D-446DD2D7249E}",1);
        Number(DesktopRegistryPolicy.Favorites,"System.IsPinnedToNameSpaceTree",1);
        Number(DesktopRegistryPolicy.Favorites,"SortOrderIndex",4);
        Number(DesktopRegistryPolicy.QuickAccess,"System.IsPinnedToNameSpaceTree",0);
        Setting(DesktopRegistryPolicy.Computer,"LocalizedString",russian?"Компьютер":"Computer","String");
        if (sevenPack is not null)
        {
            Setting(XpDesktopResources.CursorKey, "", "Windows Aero", "String");
            Number(XpDesktopResources.CursorKey, "Scheme Source", 1);
            foreach (var pair in sevenPack.Manifest.Cursors)
                Setting(XpDesktopResources.CursorKey, pair.Key, SafePath.Under(sevenPack.DirectoryPath, pair.Value), "String");
            foreach (var pair in sevenPack.Manifest.Sounds)
                Setting(@"HKCU\AppEvents\Schemes\Apps\" + pair.Key.Replace('/', '\\') + @"\.Current", "", SafePath.Under(sevenPack.DirectoryPath, pair.Value), "String");
        }
        Number(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 0);
        Number(DesktopRegistryPolicy.Advanced + @"\People", "PeopleBand", 0);
        Number(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0);
        Number(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1);
        Number(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        Number(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1);
        plan.Changes.Add(new()
        {
            Kind = ChangeKind.LanguageBar,
            Target = "Windows.LanguageBar",
            ValueKind = "LanguageBar",
            Value = "{\"legacy\":true}",
            Description = "Классическая языковая панель Windows 7 (режим ОС)"
        });
        Number(DesktopRegistryPolicy.LangBar, "ShowStatus", 4);
        Number(DesktopRegistryPolicy.LangBar, "ExtraIconsOnMinimized", 0);
        Number(DesktopRegistryPolicy.LangBar, "Label", 1);
        string stagedWallpaper = SafePath.Under(root, wallpaperTarget);
        string themeFileName = "Assets/WinMim-Windows7.theme";
        string themeContent = BuildSevenThemeFile(style, stagedWallpaper);
        FileAsset(themeFileName, [..Encoding.Unicode.GetPreamble(), ..Encoding.Unicode.GetBytes(themeContent)]);
        Setting(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes", "CurrentTheme", SafePath.Under(root, themeFileName), "String");
        foreach (var (name, value, _) in OpenGlassDwmDefaults.Values)
            Number(DesktopRegistryPolicy.Dwm, name, value);
        foreach (var (name, value) in new (string, int)[] {
            ("ColorizationColor",unchecked((int)0xC474B8FC)),
            ("ColorizationAfterglow",unchecked((int)0xC474B8FC)),
            ("ColorizationColorBalance",8),
            ("ColorizationColorBalanceOverride",8),
            ("ColorizationAfterglowBalance",43),
            ("ColorizationAfterglowBalanceOverride",43),
            ("ColorizationBlurBalance",49),
            ("ColorizationBlurBalanceOverride",49),
            ("ColorPrevalence",0),
            ("EnableWindowColorization",1) })
            Number(DesktopRegistryPolicy.Dwm, name, value);
        if (hostExecutable != null)
        {
            if (!Path.IsPathFullyQualified(hostExecutable) || hostExecutable.Contains('"')) throw new InvalidDataException("Invalid host executable path");
            Setting(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", "AeroForge", "\"" + hostExecutable + "\" -tray-only", "String");
        }
        // Native appearance mutations are part of the same write-ahead journal.
        plan.Changes.Add(new() { Kind = ChangeKind.VisualStyle, Target = "Windows.VisualStyle", ValueKind = "VisualStyle", Value = new VisualStyleState(style).Encode(), Description = "Визуальный стиль Seven" });
        plan.Changes.Add(new() { Kind = ChangeKind.Wallpaper, Target = "Windows.Wallpaper", ValueKind = "Wallpaper", Value = SafePath.Under(root, wallpaperTarget).ToUpperInvariant(), Description = "Обои рабочего стола" });
        return plan;
    }

    // Reproducible original RGBA artwork, without external image libraries or assets.
    public static byte[] TaskbarTexture()
    {
        using var png = new MemoryStream();
        png.Write([137,80,78,71,13,10,26,10]);
        void Chunk(string name, byte[] data)
        {
            byte[] type = Encoding.ASCII.GetBytes(name); Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length); png.Write(number); png.Write(type); png.Write(data);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in type.Concat(data)) { crc ^= b; for (int bit=0;bit<8;bit++) crc=(crc&1)!=0 ? (crc>>1)^0xEDB88320 : crc>>1; }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc); png.Write(number);
        }
        byte[] header = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0,4),16); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4,4),40); header[8]=8;header[9]=6;Chunk("IHDR",header);
        using var compressed = new MemoryStream();
        using (var zip = new ZLibStream(compressed, CompressionLevel.Optimal, true))
            for (int y=0;y<40;y++)
            {
                zip.WriteByte(0);
                for (int x=0;x<16;x++)
                {
                    // Calibrated to Windows 7 SP1 Aero taskbar glass on Harmony (y=728 #103650, y=729 #7FB6DD, y=760 #2380C4).
                    if (y==0) zip.Write([26,20,14,255]);
                    else if (y==1) zip.Write([255,255,255,255]);
                    else if (y<19)
                    {
                        int t=y-2;
                        zip.Write([(byte)(218-10*t/16),(byte)(236-8*t/16),(byte)(252-4*t/16),(byte)(94-7*t/16)]);
                    }
                    else
                    {
                        int t=y-19;
                        zip.Write([(byte)(208-4*t/20),(byte)(228-4*t/20),(byte)(248-3*t/20),(byte)(86+5*t/20)]);
                    }
                }
            }
        Chunk("IDAT",compressed.ToArray());Chunk("IEND",[]);return png.ToArray();
    }

    public static string BuildSevenThemeFile(string stylePath, string wallpaperPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("; Registered by WinMim for Windows Control Panel Personalization");
        sb.AppendLine("[Theme]");
        sb.AppendLine("DisplayName=Windows 7");
        sb.AppendLine();
        sb.AppendLine("[Control Panel\\Desktop]");
        sb.AppendLine("Wallpaper=" + wallpaperPath);
        sb.AppendLine("TileWallpaper=0");
        sb.AppendLine("WallpaperStyle=10");
        sb.AppendLine();
        sb.AppendLine("[VisualStyles]");
        sb.AppendLine("Path=" + stylePath);
        sb.AppendLine("ColorStyle=NormalColor");
        sb.AppendLine("Size=NormalSize");
        sb.AppendLine("ColorizationColor=0xC474B8FC");
        sb.AppendLine("AutoColorization=0");
        sb.AppendLine("Composition=1");
        sb.AppendLine();
        sb.AppendLine("[MasterThemeSelector]");
        sb.AppendLine("MTSM=RJSPBS");
        return sb.ToString();
    }

    private static string[] SevenMenuItems(bool russian)
    {
        var entries=new List<string>();
        var commands=russian
            ? new[]{("user_files",""),("lib_documents",""),("lib_pictures",""),("lib_music",""),
                ("separator",""),("games","Игры"),("computer","Компьютер"),("separator",""),
                ("control_panel","Панель управления"),("devices","Устройства и принтеры"),
                ("defaults","Программы по умолчанию"),("help","Справка и поддержка")}
            : new[]{("user_files",""),("lib_documents",""),("lib_pictures",""),("lib_music",""),
                ("separator",""),("games","Games"),("computer","Computer"),("separator",""),
                ("control_panel","Control Panel"),("devices","Devices and Printers"),
                ("defaults","Default Programs"),("help","Help and Support")};
        for(int i=0;i<commands.Length;i++)
        {
            string item="Item"+(i+1).ToString(CultureInfo.InvariantCulture);
            entries.Add(item+".Command="+commands[i].Item1);
            if(commands[i].Item2.Length!=0)entries.Add(item+".Label="+commands[i].Item2);
            if(commands[i].Item1!="separator")entries.Add(item+".Settings=NOEXPAND");
        }
        return entries.ToArray();
    }
}
