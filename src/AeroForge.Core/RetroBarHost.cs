using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AeroForge.Core;

// Each field is a logical file value in the journal. Upstream may reformat the
// JSON or add default fields; those unrelated changes must not block restoration.
public sealed class RetroBarSettingsBackend(string path):IChangeBackend
{
    public static readonly string[] Fields=["Theme","ShowQuickLaunch","QuickLaunchPath","ShowInputLanguage","CollapseNotifyIcons","CheckForUpdates","ShowDesktopButton","TaskbarScale","ShowMultiMon","AutoHide"];
    public void Validate(Change c){if(c.Kind!=ChangeKind.File||!Fields.Contains(c.Target))throw new InvalidDataException("Unknown RetroBar setting");if(c.Content!=null)using(JsonDocument.Parse(c.Content)){} }
    private JsonObject Load()=>File.Exists(path)?JsonNode.Parse(File.ReadAllText(path)) as JsonObject??throw new InvalidDataException("Invalid RetroBar settings"):new();
    public ValueState Read(Change c){Validate(c);var json=Load();return json.ContainsKey(c.Target)?new(){Exists=true,Kind="File",Bytes=JsonSerializer.SerializeToUtf8Bytes(json[c.Target])}:new();}
    public void Write(Change c,ValueState state){Validate(c);var json=Load();if(state.Exists){if(state.Kind!="File")throw new InvalidDataException("Invalid JSON snapshot");json[c.Target]=JsonNode.Parse(state.Bytes!);}else json.Remove(c.Target);if(json.Count==0){if(File.Exists(path))File.Delete(path);}else JsonFile.Write(path,json);}
    public static Plan Plan(ClassicTheme theme,string quickLaunch,string? taskbarThemeOverride=null)
    {
        var p=new Plan{ProfileId="retrobar-settings",ProfileName="Параметры классической панели",Exclusive=true};
        var values=new Dictionary<string,object>{{"Theme",taskbarThemeOverride??theme.Taskbar},{"ShowQuickLaunch",!theme.Xp && theme.QuickLaunch},{"QuickLaunchPath",quickLaunch},{"ShowInputLanguage",true},{"CollapseNotifyIcons",theme.Xp},{"CheckForUpdates",false},{"ShowDesktopButton",false},{"TaskbarScale",1},{"ShowMultiMon",false},{"AutoHide",false}};
        foreach(var (key,value) in values)p.Changes.Add(new(){Kind=ChangeKind.File,Target=key,Content=JsonSerializer.SerializeToUtf8Bytes(value),Description="RetroBar: "+key});return p;
    }
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static class RetroBarHost
{
    public const string ExecutableHash="bf3fda3e31a1839482bd3ec355cd9fffebf27d3ce378a8c0f890670e24af7d1a";
    public const string LicenseHash="3413530d8a5a30ad46de082ea70ff0e2195565499393d5156635a4787f80d215";
    public static string SettingsPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RetroBar","settings.json");
    public static string ThemesDirectory=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RetroBar","Themes");
    public const string XpBlueThemeName="WinMim XP Blue";
    public const string XpOliveThemeName="WinMim XP Olive Green";
    public const string XpSilverThemeName="WinMim XP Silver";

    private static readonly HashSet<string> ManagedXpThemeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        XpBlueThemeName,
        XpOliveThemeName,
        XpSilverThemeName,
        "Windows XP Blue",
        "Windows XP Olive Green",
        "Windows XP Silver"
    };

    public static bool IsManagedXpTheme(string? name) =>
        !string.IsNullOrWhiteSpace(name) && ManagedXpThemeNames.Contains(name.Trim());

    public static bool AreCustomXpThemesStaged(string? themesDirectory = null)
    {
        string dir = themesDirectory ?? ThemesDirectory;
        return File.Exists(Path.Combine(dir, XpBlueThemeName + ".xaml"))
            && File.Exists(Path.Combine(dir, XpOliveThemeName + ".xaml"))
            && File.Exists(Path.Combine(dir, XpSilverThemeName + ".xaml"));
    }

    public static bool AreCustomXpThemesCurrent(string? themesDirectory = null)
    {
        string dir = themesDirectory ?? ThemesDirectory;
        foreach (var change in BuildXpThemesPlan().Changes)
        {
            string path = Path.Combine(dir, change.Target);
            if (!File.Exists(path) || change.Content is null)
                return false;
            byte[] actual = File.ReadAllBytes(path);
            if (!Hashing.Bytes(actual).Equals(Hashing.Bytes(change.Content), StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static readonly HashSet<string> LegacyManagedXpThemeHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        // Exact SHA-256 hashes of historical WinMim 4.0.405 / 4.0.406 rendered XP RetroBar XAML templates (LF and CRLF).
        "2b1872fdca13aaa5c4caa9edae290ec2f6d760e0defee64e427d500e57383da3", // 405 Windows XP Blue LF
        "ed2ca6c02e8354b8f9f0caa3ded6b95b53633d9f91f1845a1baf5ed17fe0a604", // 405 Windows XP Blue CRLF
        "4e92accf8b15105e3845847283bd71b3d80ecc9b650a873bb0020104af728779", // 405 Windows XP Olive Green LF
        "58afc34714c90b278a8d744f164aa2e588aea65122685b5b156cb8a9109742bf", // 405 Windows XP Olive Green CRLF
        "9a00fdb3e4fde24fb0f93a4901bb5ca9d4849bdb7e51865942fd785e7c4494ef", // 405 Windows XP Silver LF
        "17b36aa30ef4be83da6cb38ea6fdc27eb666e83346271194296f2e88cebeaae4", // 405 Windows XP Silver CRLF
        "70b7f327a47f9f08e91c869a415ab0c02c6f2d9fae2232d429889521a8e7e00b", // 406 Windows XP Blue LF
        "29de6fb36050c6925ee5812d9ce6b8f9c55fbe3bca20276e275d6505583de941", // 406 Windows XP Blue CRLF
        "0d53d06ce8c3a9c27d2b20c7375a76ce11acd1fe319c10036e18d86e5e6bf287", // 406 Windows XP Olive Green LF
        "54303cbd0360f708dcc7b87fbf347aa9c206b1a9c1ffe293725ae558874a214a", // 406 Windows XP Olive Green CRLF
        "e9c5f367e43d002d40b9b04b90dbd8374dd945c7ce792b6b8076d341b29e17e3", // 406 Windows XP Silver LF
        "1725343e515a061df5e8c0f76c0eb107523b782552242cffedf2037db1374607", // 406 Windows XP Silver CRLF
        "18390c344e57ae8b694a95fce49b9ebdb4974b4f475a5824911eda3247e8d6bd", // 407 Windows XP Blue LF
        "8373300e0e454aa6db7fae9655302487915971cf2825ccd1f96cfcd5fbbb0cef", // 407 Windows XP Blue CRLF
        "929399d10ffb9266e70401de4110b5646a6ecc6a6d509433f9c9217e1d46bbcd", // 407 Windows XP Olive Green LF
        "ed150dfa0dff940e0ce43a837e2667176bbe01388cd364b6e1315525c319eac2", // 407 Windows XP Olive Green CRLF
        "350f1c819bf74d6c54703168be907f76ead096550ed4cef68bb899c2cb628d89", // 407 Windows XP Silver LF
        "8acd6edbec6970925ced0f3c917f6e6dd4589506403c4d56e0013c85fb79b1d5", // 407 Windows XP Silver CRLF
    };

    public static bool IsExactManagedXpThemeXaml(byte[]? bytes, JournalEntry? entry = null)
    {
        if (bytes is null || bytes.Length == 0)
            return false;
        string actualHash = Hashing.Bytes(bytes);
        if (entry is not null && string.Equals(entry.ExpectedAfter, "file:" + actualHash, StringComparison.OrdinalIgnoreCase))
            return true;
        if (LegacyManagedXpThemeHashes.Contains(actualHash))
            return true;
        foreach (var change in BuildXpThemesPlan().Changes)
        {
            if (change.Content is not null && actualHash.Equals(Hashing.Bytes(change.Content), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsCurrentCustomXpThemeFile(string themeName, string? themesDirectory = null)
    {
        string dir = themesDirectory ?? ThemesDirectory;
        var expected = BuildXpThemesPlan().Changes
            .FirstOrDefault(c => c.Target.Equals(themeName + ".xaml", StringComparison.OrdinalIgnoreCase));
        if (expected?.Content is null)
            return false;
        string path = Path.Combine(dir, expected.Target);
        if (!File.Exists(path))
            return false;
        return Hashing.Bytes(File.ReadAllBytes(path))
            .Equals(Hashing.Bytes(expected.Content), StringComparison.OrdinalIgnoreCase);
    }

    public static string BuiltInFallbackTheme(string themeName) => themeName switch
    {
        _ when themeName.Equals(XpOliveThemeName, StringComparison.OrdinalIgnoreCase) => "Windows XP Olive Green",
        _ when themeName.Equals(XpSilverThemeName, StringComparison.OrdinalIgnoreCase) => "Windows XP Silver",
        _ when themeName.Equals(XpBlueThemeName, StringComparison.OrdinalIgnoreCase) => "Windows XP Blue",
        _ => themeName
    };

    public static string ResolveXpThemeForSettings(string desiredTheme, string? themesDirectory = null)
    {
        if (!desiredTheme.StartsWith("WinMim XP ", StringComparison.OrdinalIgnoreCase))
            return desiredTheme;
        return IsCurrentCustomXpThemeFile(desiredTheme, themesDirectory)
            ? desiredTheme
            : BuiltInFallbackTheme(desiredTheme);
    }

    public static Plan BuildXpThemesPlan()
    {
        var plan = new Plan
        {
            ProfileId = "winmim-xp-retrobar-themes",
            ProfileName = "Темы панели задач WinMim XP Luna",
            Exclusive = true
        };
        foreach (var (customName, baseName) in new[]
        {
            (XpBlueThemeName, "Windows XP Blue"),
            (XpOliveThemeName, "Windows XP Olive Green"),
            (XpSilverThemeName, "Windows XP Silver")
        })
        {
            plan.Changes.Add(new Change
            {
                Kind = ChangeKind.File,
                Target = customName + ".xaml",
                Content = System.Text.Encoding.UTF8.GetBytes(RenderXpThemeXaml(baseName)),
                Description = "Тема RetroBar: " + customName
            });
        }
        return plan;
    }

    public static string RenderXpThemeXaml(string baseThemeName)
    {
        string blueOverrides = baseThemeName.Equals("Windows XP Blue", StringComparison.OrdinalIgnoreCase)
            ? """

    <!-- Exact 29-row Windows XP SP3 Luna Blue taskbar interior (y=739..767 under 1px #3168D5 border).
         Uses a DrawingBrush with 29 discrete 1-unit GeometryDrawing bands to avoid WPF LinearGradientBrush LUT smoothing. -->
    <DrawingBrush x:Key="TaskbarBackground" Stretch="Fill" Viewbox="0,0,1,29" ViewboxUnits="Absolute">
        <DrawingBrush.Drawing>
            <DrawingGroup>
                <GeometryDrawing Brush="#3888E9"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,0,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#4993E6"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,1,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#307BE5"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,2,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#286ADD"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,3,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245DD7"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,4,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2359D6"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,5,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2257D5"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,6,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2257D5"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,7,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2257D6"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,8,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2157D7"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,9,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2259D7"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,10,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#225AD9"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,11,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#235BD9"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,12,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#235CDB"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,13,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245DDB"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,14,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245EDC"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,15,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245DDB"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,16,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245EDC"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,17,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#255FDC"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,18,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2660DD"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,19,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2661DD"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,20,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2662DF"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,21,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2662DF"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,22,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2663E0"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,23,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2663E0"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,24,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2561DE"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,25,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#235BD9"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,26,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#1E50C4"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,27,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#1941A5"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,28,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
            </DrawingGroup>
        </DrawingBrush.Drawing>
    </DrawingBrush>

    <DrawingBrush x:Key="TaskbarBackgroundTall" Stretch="Fill" Viewbox="0,0,1,29" ViewboxUnits="Absolute">
        <DrawingBrush.Drawing>
            <DrawingGroup>
                <GeometryDrawing Brush="#3888E9"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,0,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#4993E6"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,1,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#307BE5"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,2,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#286ADD"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,3,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245DD7"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,4,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2359D6"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,5,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2257D5"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,6,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2257D5"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,7,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2257D6"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,8,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2157D7"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,9,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2259D7"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,10,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#225AD9"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,11,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#235BD9"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,12,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#235CDB"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,13,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245DDB"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,14,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245EDC"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,15,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245DDB"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,16,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#245EDC"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,17,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#255FDC"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,18,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2660DD"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,19,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2661DD"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,20,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2662DF"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,21,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2662DF"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,22,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2663E0"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,23,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2663E0"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,24,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#2561DE"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,25,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#235BD9"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,26,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#1E50C4"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,27,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
                <GeometryDrawing Brush="#1941A5"><GeometryDrawing.Geometry><RectangleGeometry Rect="0,28,1,1" /></GeometryDrawing.Geometry></GeometryDrawing>
            </DrawingGroup>
        </DrawingBrush.Drawing>
    </DrawingBrush>

    <SolidColorBrush x:Key="TaskButtonInnerBottomBorder" Color="#316CE4" />
    <SolidColorBrush x:Key="TaskButtonBottomBorder" Color="#2653BA" />
    <LinearGradientBrush x:Key="TaskButtonBackground" StartPoint="0,0" EndPoint="0,1">
        <GradientStop Color="#4892F7" Offset="0.00" />
        <GradientStop Color="#4D8BF1" Offset="0.05" />
        <GradientStop Color="#4286F4" Offset="0.10" />
        <GradientStop Color="#3D82F4" Offset="0.15" />
        <GradientStop Color="#397DF3" Offset="0.25" />
        <GradientStop Color="#3980F4" Offset="0.50" />
        <GradientStop Color="#3980F4" Offset="1.00" />
    </LinearGradientBrush>

    <SolidColorBrush x:Key="TaskButtonTopBorderPressed" Color="#1E64D3" />
    <SolidColorBrush x:Key="TaskButtonBottomBorderPressed" Color="#0C3CAC" />
    <SolidColorBrush x:Key="TaskButtonInnerBottomBorderPressed" Color="#1F55B8" />
    <LinearGradientBrush x:Key="TaskButtonBackgroundPressed" StartPoint="0,0" EndPoint="0,1">
        <GradientStop Color="#123D94" Offset="0.00" />
        <GradientStop Color="#184AA6" Offset="0.05" />
        <GradientStop Color="#1951BC" Offset="0.10" />
        <GradientStop Color="#1951B9" Offset="0.20" />
        <GradientStop Color="#1A52B8" Offset="0.30" />
        <GradientStop Color="#1A50B8" Offset="0.50" />
        <GradientStop Color="#1A50B8" Offset="0.85" />
        <GradientStop Color="#1F55B8" Offset="0.95" />
        <GradientStop Color="#1F55B8" Offset="1.00" />
    </LinearGradientBrush>
"""
            : "";

        return $$"""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <ResourceDictionary.MergedDictionaries>
        <ResourceDictionary Source="pack://siteoforigin:,,,/Themes/{{baseThemeName}}.xaml" />
    </ResourceDictionary.MergedDictionaries>

    <!-- Authentic Windows XP SP3 Luna taskbar refinements: inherit base inter-button gap (0px Blue/Olive, 1px Silver), crisp Bold Italic Start label, exact Start->Task1 gap (x=106), centered clock. -->
{{blueOverrides}}
    <DropShadowEffect x:Key="StartLabelShadow"
                      Color="#454c10"
                      Direction="315"
                      ShadowDepth="1"
                      BlurRadius="2"
                      Opacity="0.95" />

    <Style TargetType="ToggleButton"
           x:Key="StartButton"
           BasedOn="{StaticResource StartButton}">
        <Setter Property="Height" Value="32" />
        <Setter Property="Margin" Value="0,0,3,-3" />
    </Style>

    <Style TargetType="TextBlock"
           x:Key="StartLabel"
           BasedOn="{StaticResource StartLabel}">
        <Setter Property="FontWeight" Value="Bold" />
        <Setter Property="Margin" Value="0,0,22,1" />
        <Setter Property="Effect" Value="{DynamicResource StartLabelShadow}" />
    </Style>

    <Style TargetType="TextBlock"
           x:Key="Clock"
           BasedOn="{StaticResource Clock}">
        <Setter Property="Margin" Value="8,0,10,1" />
    </Style>
</ResourceDictionary>
""";
    }
    private static string Executable(string root)=>SafePath.Under(root,"Runtime/RetroBar/RetroBar.exe");
    public static void AddFiles(Plan plan,string content)
    {
        foreach(var (name,hash) in new[]{("RetroBar.exe",ExecutableHash),("License.txt",LicenseHash)})
        {
            string path=SafePath.Under(content,"classic-runtime/retrobar/"+name);
            if(!File.Exists(path)||Hashing.Bytes(File.ReadAllBytes(path))!=hash)throw new InvalidDataException("Подготовьте проверенный RetroBar: python tools/fetch_classic_runtime.py");
            plan.Changes.Add(new(){Kind=ChangeKind.File,Target="Runtime/RetroBar/"+name,Content=File.ReadAllBytes(path),Description="Классическая панель RetroBar: "+name});
        }
    }
    private static bool IsExited(Process process)
    {
        try { return process.HasExited; }
        catch (System.ComponentModel.Win32Exception) { return false; }
        catch (InvalidOperationException) { return true; }
    }
    private static bool HasLiveInstance()
    {
        foreach(var p in Process.GetProcessesByName("RetroBar"))using(p)
            if(!IsExited(p))return true;
        return false;
    }
    public static void EnsureNoForeignInstance(string root)
    {
        foreach(var p in Process.GetProcessesByName("RetroBar"))using(p)
        {
            if(IsExited(p))continue;
            string? image=WindowsProcessInfo.ImagePath(p.Id);
            if(image==null&&IsExited(p))continue;
            if(!string.Equals(image,Executable(root),StringComparison.OrdinalIgnoreCase))throw new IOException("Уже работает отдельный RetroBar. Завершите его перед применением.");
        }
    }
    public static async Task StopAsync(string root)
    {
        EnsureNoForeignInstance(root);
        Exception? lastError = null;
        foreach(var p in Process.GetProcessesByName("RetroBar"))using(p)
        {
            try
            {
                if(IsExited(p))continue;
                p.CloseMainWindow();
                try{await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(1500));}
                catch(TimeoutException)
                {
                    if(!IsExited(p))
                    {
                        p.Kill();
                        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    }
                }
            }
            catch(InvalidOperationException){}
            catch(System.ComponentModel.Win32Exception ex){ lastError = ex; }
        }
        var settle=DateTime.UtcNow.AddSeconds(2);
        while(DateTime.UtcNow<settle&&HasLiveInstance())await Task.Delay(100);
        if(HasLiveInstance())
            throw new IOException("Не удалось завершить процесс RetroBar.", lastError);
    }
    public static async Task StartAsync(string root)
    {
        EnsureNoForeignInstance(root);if(HasLiveInstance())return;
        string path=Executable(root);if(!File.Exists(path)||Hashing.Bytes(File.ReadAllBytes(path))!=ExecutableHash)throw new IOException("RetroBar отсутствует или изменён");
        using var p=Process.Start(new ProcessStartInfo(path){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)!,CreateNoWindow=true})??throw new IOException("Не удалось запустить RetroBar");
        // A process handle alone is not readiness. Wait for its taskbar window.
        var deadline=DateTime.UtcNow.AddSeconds(30);
        while(DateTime.UtcNow<deadline){p.Refresh();if(p.HasExited)throw new IOException("RetroBar завершился при запуске");if(p.MainWindowHandle!=IntPtr.Zero)return;await Task.Delay(200);}
        throw new TimeoutException("Панель RetroBar не появилась");
    }
}
