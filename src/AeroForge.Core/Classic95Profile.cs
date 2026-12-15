using System.Globalization;
using System.Runtime.Versioning;
namespace AeroForge.Core;

[SupportedOSPlatform("windows")]
public static class Classic95Profile
{
    public const string PrivateIcons=@"C:\AeroForgeLab\PrivateAssets\Windows95Icons";
    public static bool HasOriginalIcons=>Directory.Exists(PrivateIcons);
    public const string ColorsKey=@"HKCU\Control Panel\Colors",MetricsKey=@"HKCU\Control Panel\Desktop\WindowMetrics";
    private static readonly string[] MetricNames=["CaptionFont","SmCaptionFont","MenuFont","StatusFont","MessageFont","IconFont","BorderWidth","PaddedBorderWidth","ScrollWidth","ScrollHeight","CaptionWidth","CaptionHeight","SmCaptionWidth","SmCaptionHeight","MenuWidth","MenuHeight"];
    private static readonly string[] ShellNames=["MenuCaption","SkinOptionsC1","MenuItems1","RecentPrograms","PinnedPrograms","PinnedItemsPath","SmallIconSize","SkinC1","SkinVariationC1","SearchBox","TaskbarTexture","MenuStyle","EnableStartButton","MouseClick","WinKey","CustomTaskbar","TaskbarLook","TaskbarOpacity","TaskbarColor","TaskbarTextColor","StartButtonText","StartButtonIcon","StartButtonIconSize","StartButtonType","StartButtonPath","StartButtonSize","SkipMetro","StartScreenShortcut","RecentMetroApps","GlassOverride","EnableGlass","SkinC2","SkinOptionsC2","SkinVariationC2","MenuItems2","UserNameCommand","UserPictureCommand"];
    public static bool Allows(Change change)=>change.Kind==ChangeKind.Registry &&
        (change.Target==ColorsKey && ClassicAppearance.ColorNames.Contains(change.ValueName)
        ||change.Target==MetricsKey && MetricNames.Contains(change.ValueName)
        ||change.Target==DesktopRegistryPolicy.Shell && ShellNames.Contains(change.ValueName)
        ||change.Target==DesktopRegistryPolicy.Advanced && new[]{"TaskbarGlomLevel","MMTaskbarGlomLevel","TaskbarSmallIcons","ListviewShadow","LaunchTo","AlwaysShowMenus","AutoCheckSelect","ShowTaskViewButton","TaskbarSizeMove","DisablePreviewDesktop","NavPaneExpandToCurrentFolder"}.Contains(change.ValueName)
        ||change.Target==DesktopRegistryPolicy.Computer && change.ValueName=="LocalizedString");
    public static Plan Build(string content,string root,ClassicAppearanceState original,string? privateIcons=null,string target="windows-95",XpThemePack? xpPack=null)
    {
        var theme=ClassicThemes.Get(target);
        var xp=theme.Xp?xpPack??XpThemePack.ReadDefault(content):null;
        var desired=ClassicAppearance.Desired(original,target,xp?.Manifest.Color);
        var plan=new Plan{ProfileId=target=="windows-95"?"desktop-windows95":"desktop-"+target,ProfileName=theme.Name+" — экспериментальный профиль",Exclusive=true};
        bool russian = !UiText.Language.Equals("en", StringComparison.OrdinalIgnoreCase);
        if(xp!=null)
        {
            plan.Changes.AddRange(xp.Stage());
            plan.Changes.AddRange(XpDesktopResources.Build(xp.Manifest,root));
            plan.Changes.Add(new(){Kind=ChangeKind.VisualStyle,Target="Windows.VisualStyle",ValueKind="VisualStyle",Value=xp.Style.Encode(),Description="Визуальный стиль Windows XP Luna"});
        }
        void Set(string key,string name,string value,string kind="String")=>plan.Changes.Add(new(){Kind=ChangeKind.Registry,Target=key,ValueName=name,ValueKind=kind,Value=value,Description=theme.Name+": "+name});
        for(int i=0;i<ClassicAppearance.ColorNames.Length;i++)Set(ColorsKey,ClassicAppearance.ColorNames[i],ClassicAppearance.RgbText(desired.Colors[i]));
        plan.Changes.AddRange(theme.Xp?XpAppearance.PersistentMetrics(desired,XpAppearance.SystemDpi):ClassicAppearance.PersistentMetrics(desired));
        foreach(var (name,value) in new[]{("MenuStyle","Classic1"),("SkinC1","Classic Skin"),("SkinVariationC1",""),("SearchBox","Hide"),("TaskbarLook","Opaque"),("TaskbarTexture",""),("StartButtonType","ClasicButton"),("StartButtonText",russian?"Пуск":"Start"),("StartButtonIcon",@"%SystemRoot%\System32\slui.exe, 2"),("StartButtonPath",""),("MouseClick","ClassicMenu"),("WinKey","ClassicMenu")})Set(DesktopRegistryPolicy.Shell,name,value);
        Set(DesktopRegistryPolicy.Shell,"MenuCaption",theme.Name);
        Set(DesktopRegistryPolicy.Shell,"RecentPrograms",theme.Xp?"6":"0","DWord");
        Set(DesktopRegistryPolicy.Shell,"PinnedPrograms","PinnedItems");
        Set(DesktopRegistryPolicy.Shell,"PinnedItemsPath",SafePath.Under(root,theme.Xp?"Pinned":"EmptyPinned"));
        Set(DesktopRegistryPolicy.Shell,"SmallIconSize","16","DWord");
        Set(DesktopRegistryPolicy.Shell,"SkinOptionsC1",System.Text.Json.JsonSerializer.Serialize(new[]{"CAPTION=1","USER_IMAGE=0","USER_NAME=0","SMALL_ICONS=1","THICK_BORDER=1","SOLID_SELECTION=1"}),"MultiString");
        string[] menu=[
            "Items=ProgramsMenu, DocumentsMenu, SettingsMenu, FindMenu, HelpItem, RunItem, SEPARATOR, ShutdownItem",
            "ProgramsMenu.Command=programs","ProgramsMenu.Label="+(russian?"Программы":"Programs"),"ProgramsMenu.Icon=shell32.dll,326",
            "DocumentsMenu.Command=recent_documents","DocumentsMenu.Label="+(russian?"Документы":"Documents"),"DocumentsMenu.Icon=shell32.dll,327",
            "SettingsMenu.Command=settings","SettingsMenu.Label="+(russian?"Настройка":"Settings"),"SettingsMenu.Items=ControlPanelItem, PrintersItem, TaskbarItem","SettingsMenu.Icon=shell32.dll,330",
            "ControlPanelItem.Command=control_panel","ControlPanelItem.Label="+(russian?"Панель управления":"Control Panel"),
            "PrintersItem.Command=printers","PrintersItem.Label="+(russian?"Принтеры и факсы":"Printers and Faxes"),
            "TaskbarItem.Command=taskbar_settings","TaskbarItem.Label="+(russian?"Панель задач и меню «Пуск»":"Taskbar and Start Menu"),
            "FindMenu.Command=search","FindMenu.Label="+(russian?"Поиск":"Search"),"FindMenu.Icon=shell32.dll,323",
            "HelpItem.Command=help","HelpItem.Label="+(russian?"Справка и поддержка":"Help and Support"),"HelpItem.Icon=imageres.dll,99",
            "RunItem.Command=run","RunItem.Label="+(russian?"Выполнить…":"Run..."),"RunItem.Icon=shell32.dll,328",
            "ShutdownItem.Command=shutdown_box","ShutdownItem.Label="+(russian?"Выключение…":"Turn Off Computer..."),"ShutdownItem.Icon=shell32.dll,329"];
        if(theme.QuickLaunch)
            menu=menu.Select(line=>line.StartsWith("Items=")?line.Replace("DocumentsMenu, SettingsMenu","DocumentsMenu, FavoritesItem, SettingsMenu"):line)
                .Concat(new[]{"FavoritesItem.Command=favorites","FavoritesItem.Label="+(russian?"Избранное":"Favorites")}).ToArray();
        if(theme.Xp)
        {
            menu=menu.Where(line=>
                !line.StartsWith("Items=")
                && !line.StartsWith("ProgramsMenu.Label=")
                && !line.StartsWith("ProgramsMenu.Icon=")
                && !line.StartsWith("DocumentsMenu.Label=")
                && !line.StartsWith("ShutdownItem.")).Concat(new[]{
                "Items=COLUMN_PADDING, SEPARATOR, ProgramsMenu, COLUMN_BREAK, UserDocumentsItem, DocumentsMenu, UserPicturesItem, UserMusicItem, ComputerItem, NetworkItem, SEPARATOR, ControlPanelItem, PrintersItem, SEPARATOR, HelpItem, FindMenu, RunItem2",
                "ProgramsMenu.Label="+(russian?"Все программы":"All Programs"),
                "ProgramsMenu.Icon=none",
                "DocumentsMenu.Label="+(russian?"Недавние документы":"My Recent Documents"),
                "UserDocumentsItem.Command=user_documents","UserDocumentsItem.Label="+(russian?"Мои документы":"My Documents"),"UserDocumentsItem.Settings=NOEXPAND",
                "UserPicturesItem.Command=user_pictures","UserPicturesItem.Label="+(russian?"Мои рисунки":"My Pictures"),"UserPicturesItem.Settings=NOEXPAND",
                "UserMusicItem.Command=user_music","UserMusicItem.Label="+(russian?"Моя музыка":"My Music"),"UserMusicItem.Settings=NOEXPAND",
                "ComputerItem.Command=computer","ComputerItem.Label="+(russian?"Мой компьютер":"My Computer"),"ComputerItem.Settings=NOEXPAND",
                "NetworkItem.Command=network_connections","NetworkItem.Label="+(russian?"Сетевое окружение":"My Network Places"),"NetworkItem.Settings=NOEXPAND",
                "ControlPanelItem.Settings=NOEXPAND",
                "PrintersItem.Settings=NOEXPAND",
                "FindMenu.Settings=NOEXPAND",
                "RunItem2.Command=run","RunItem2.Label="+(russian?"Выполнить…":"Run..."),"RunItem2.Icon=shell32.dll,328"}).ToArray();
        }

        string iconDirectory = privateIcons ?? PrivateIcons;
        bool originals = xp is not null || Directory.Exists(iconDirectory);
        var manifest=xp!=null
            ? new AssetManifest{Icons=xp.Manifest.Icons,Files=xp.Manifest.Files.Select(f=>new Asset{Name=f.Name,Sha256=f.Sha256}).ToArray()}
            : JsonFile.Read<AssetManifest>(SafePath.Under(content,originals?"classic95/original-reference.json":"classic95/sources.json"));
        var icons=originals?manifest.Icons:new Dictionary<string,string>{{"computer","mycomputer_1_G3M_icon.ico"},{"documents","mydocuments_vlJ_icon.ico"},{"network","network_1_jsM_icon.ico"},{"recycle-empty","bin1_1_9fQ_icon.ico"},{"recycle-full","bin2_1_3l0_icon.ico"}};
        if (!theme.Xp)
        {
            foreach(string role in new[]{"computer","documents","network","recycle-empty","recycle-full"})
                if(!icons.TryGetValue(role,out string? name)||!manifest.Files.Any(f=>f.Name==name))throw new InvalidDataException("Неполный набор значков "+theme.Name+": "+role);
        }
        bool HasIcon(string role, out string path)
        {
            if (icons.TryGetValue(role, out string? name) && manifest.Files.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                path = SafePath.Under(root, "Assets/" + name) + ",0";
                return true;
            }
            path = "";
            return false;
        }
        if(originals)
        {
            var menuIcons=new Dictionary<string,string>{{"ProgramsMenu","programs"},{"DocumentsMenu","documents"},{"SettingsMenu","settings"},{"FindMenu","search"},{"HelpItem","help"},{"RunItem","run"},{"RunItem2","run"},{"LogOffItem","logoff"},{"ShutdownItem","shutdown"}};
            menu=menu.Select(line=>{if(line.EndsWith(".Icon=none",StringComparison.OrdinalIgnoreCase))return line;int at=line.IndexOf(".Icon=",StringComparison.Ordinal);if(at<=0||!menuIcons.TryGetValue(line[..at],out string? role))return line;if(HasIcon(role,out string iconPath))return line[..(at+6)]+iconPath;if(role=="logoff"&&HasIcon("shutdown",out string fallback))return line[..(at+6)]+fallback;return line;}).ToArray();
            var extraMenuIcons = new List<string>();
            if (HasIcon("printers", out string printersIcon)) extraMenuIcons.Add("PrintersItem.Icon=" + printersIcon);
            if (HasIcon("settings", out string settingsIcon)) extraMenuIcons.Add("ControlPanelItem.Icon=" + settingsIcon);
            if (HasIcon("computer", out string computerIcon)) extraMenuIcons.Add("ComputerItem.Icon=" + computerIcon);
            if (HasIcon("documents", out string documentsIcon)) extraMenuIcons.Add("UserDocumentsItem.Icon=" + documentsIcon);
            if (HasIcon("network", out string networkIcon)) extraMenuIcons.Add("NetworkItem.Icon=" + networkIcon);
            if (extraMenuIcons.Count > 0) menu = menu.Concat(extraMenuIcons).ToArray();
            if (HasIcon("start", out string startIcon))
                plan.Changes.Single(c=>c.Kind==ChangeKind.Registry&&c.Target==DesktopRegistryPolicy.Shell&&c.ValueName=="StartButtonIcon").Value=startIcon;
            if (HasIcon("settings", out string cplIcon))
                foreach(string clsid in new[]{"{26EE0668-A00A-44D7-9371-BEB064C98683}","{21EC2020-3AEA-1069-A2DD-08002B30309D}","{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"})
                    foreach(string prefix in new[]{@"HKCU\Software\Classes\CLSID\",@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\"})Set(prefix+clsid+@"\DefaultIcon","",cplIcon);
        }
        // Suppress Open-Shell's first-run Settings dialog so clicking Start opens the menu immediately.
        Set(@"HKCU\Software\OpenShell\StartMenu","ShowedStyle2","1","DWord");
        Set(DesktopRegistryPolicy.Shell,theme.Xp?"MenuItems2":"MenuItems1",System.Text.Json.JsonSerializer.Serialize(menu),"MultiString");
        if(theme.Xp){
            Set(DesktopRegistryPolicy.Advanced,"LaunchTo","1","DWord");
            Set(DesktopRegistryPolicy.Advanced,"AlwaysShowMenus","1","DWord");
            // classic-explorer-statusbar provides the XP status bar; keep Win10's modern bar off to prevent duplicates.
            Set(DesktopRegistryPolicy.Advanced,"ShowStatusBar","0","DWord");
            Set(DesktopRegistryPolicy.Advanced,"AutoCheckSelect","0","DWord");
            Set(DesktopRegistryPolicy.Advanced,"NavPaneExpandToCurrentFolder","0","DWord");
            // Native Windows XP Alt+Tab dialog (built into Windows 10 Explorer).
            Set(DesktopRegistryPolicy.Explorer,"AltTabSettings","1","DWord");
            // Show classic XP desktop icons: My Computer, My Documents, My Network Places.
            Set(DesktopRegistryPolicy.HiddenDesktopIcons,"{20D04FE0-3AEA-1069-A2D8-08002B30309D}","0","DWord");
            Set(DesktopRegistryPolicy.HiddenDesktopIcons,"{59031A47-3F72-44A7-89C5-5595FE6B30EE}","0","DWord");
            Set(DesktopRegistryPolicy.HiddenDesktopIcons,"{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}","0","DWord");
            // Hide modern Windows 10 Quick Access, Search box, People band, and dark/transparent UI.
            Set(DesktopRegistryPolicy.QuickAccess,"System.IsPinnedToNameSpaceTree","0","DWord");
            Set(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search","SearchboxTaskbarMode","0","DWord");
            Set(DesktopRegistryPolicy.Advanced + @"\People","PeopleBand","0","DWord");
            Set(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency","0","DWord");
            Set(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme","1","DWord");
            Set(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme","1","DWord");
            // Classic Windows XP 32x32 desktop icon grid & XP Category Control Panel view.
            Set(@"HKCU\Software\Microsoft\Windows\Shell\Bags\1\Desktop","IconSize","32","DWord");
            Set(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\ControlPanel","AllItemsIconView","0","DWord");
            Set(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\ControlPanel","StartupPage","0","DWord");
            // Open-Shell ClassicExplorer XP Standard Buttons toolbar (journaled & reversible).
            // ShowedToolbar=0 prompts Open-Shell ExplorerBHO to show its toolbar band on first open.
            const string classicExplorerSettings = @"HKCU\Software\OpenShell\ClassicExplorer\Settings";
            Set(@"HKCU\Software\OpenShell\ClassicExplorer","ShowedToolbar","0","DWord");
            Set(classicExplorerSettings,"BigButtons","1","DWord");
            Set(classicExplorerSettings,"SameSizeButtons","0","DWord");
            Set(classicExplorerSettings,"ToolbarListMode","1","DWord");
            Set(classicExplorerSettings,"ShowCaption","0","DWord");
            Set(classicExplorerSettings,"ShowIcon","1","DWord");
            Set(classicExplorerSettings,"ShowStatusBar","0","DWord");
            Set(classicExplorerSettings,"ReplaceFileUI","0","DWord");
            Set(classicExplorerSettings,"ShowUpButton","1","DWord");
            Set(classicExplorerSettings,"TreeStyle","XPSimple");
            Set(classicExplorerSettings,"NavigationPaneStyle","XPSimple");
            Set(classicExplorerSettings,"ToolbarItems",System.Text.Json.JsonSerializer.Serialize(new[]{
                "Items=UpItem, SEPARATOR, CutItem, CopyItem, PasteItem, DeleteItem, SEPARATOR, PropertiesItem, ViewTilesItem, ViewIconsItem, ViewListItem, ViewDetailsItem",
                "UpItem.Command=up","UpItem.Tip="+(russian?"Вверх":"Up"),
                "CutItem.Command=cut","CutItem.Tip="+(russian?"Вырезать":"Cut"),
                "CopyItem.Command=copy","CopyItem.Tip="+(russian?"Копировать":"Copy"),
                "PasteItem.Command=paste","PasteItem.Tip="+(russian?"Вставить":"Paste"),
                "DeleteItem.Command=delete","DeleteItem.Tip="+(russian?"Удалить":"Delete"),
                "PropertiesItem.Command=properties","PropertiesItem.Tip="+(russian?"Свойства":"Properties"),
                "ViewTilesItem.Command=viewtiles","ViewTilesItem.Tip="+(russian?"Плитка":"Tiles"),
                "ViewIconsItem.Command=viewicons","ViewIconsItem.Tip="+(russian?"Значки":"Icons"),
                "ViewListItem.Command=viewlist","ViewListItem.Tip="+(russian?"Список":"List"),
                "ViewDetailsItem.Command=viewdetails","ViewDetailsItem.Tip="+(russian?"Таблица":"Details")
            }),"MultiString");

            plan.Changes.Single(c=>c.Target==DesktopRegistryPolicy.Shell&&c.ValueName=="MenuStyle").Value="Classic2";
            Set(DesktopRegistryPolicy.Shell,"SkinC2","Windows XP Luna");
            Set(DesktopRegistryPolicy.Shell,"SkinVariationC2",xp?.OpenShellVariation ?? "");
            if(xp?.Manifest.MenuSkin is string menuSkin)
            {
                string skins=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Open-Shell","Skins");
                string path=SafePath.Under(root,"XP/"+menuSkin);
                plan.Changes.Single(c=>c.Target==DesktopRegistryPolicy.Shell&&c.ValueName=="SkinC2").Value=Path.GetRelativePath(skins,Path.ChangeExtension(path,null));
            }
            Set(DesktopRegistryPolicy.Shell,"SkinOptionsC2",System.Text.Json.JsonSerializer.Serialize(new[]{"USER_IMAGE=1","USER_NAME=1","SMALL_ICONS=0","NO_ICONS=0","LARGE_FONT=0"}),"MultiString");
            Set(DesktopRegistryPolicy.Shell,"UserNameCommand","control.exe /name Microsoft.UserAccounts");
            Set(DesktopRegistryPolicy.Shell,"UserPictureCommand","control.exe /name Microsoft.UserAccounts");
        }
        foreach(var (name,value) in new[]{("EnableStartButton",target=="windows-95"?1:0),("CustomTaskbar",target=="windows-95"?1:0),("TaskbarOpacity",100),("TaskbarColor",theme.Face),("TaskbarTextColor",0),("StartButtonSize",0),("StartButtonIconSize",16),("SkipMetro",1),("StartScreenShortcut",0),("RecentMetroApps",0),("GlassOverride",1),("EnableGlass",0)})Set(DesktopRegistryPolicy.Shell,name,value.ToString(CultureInfo.InvariantCulture),"DWord");
        foreach(var (name,value) in new[]{("TaskbarGlomLevel",2),("MMTaskbarGlomLevel",2),("TaskbarSmallIcons",1),("ListviewShadow",theme.Xp?1:0),("ShowTaskViewButton",0),("TaskbarSizeMove",0),("DisablePreviewDesktop",1)})Set(DesktopRegistryPolicy.Advanced,name,value.ToString(CultureInfo.InvariantCulture),"DWord");
        Set(DesktopRegistryPolicy.Computer,"LocalizedString",russian?"Мой компьютер":"My Computer");
        var hashComparison = xp is null ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach(var asset in manifest.Files)
        {
            if(!asset.Name.EndsWith(".ico",StringComparison.OrdinalIgnoreCase))continue;
            byte[] bytes = xp?.GetVerifiedFileBytes(asset.Name) ?? File.ReadAllBytes(originals
                ? SafePath.Under(iconDirectory, asset.Name) : SafePath.Under(content, "classic95/" + asset.Name));
            if(!Hashing.Bytes(bytes).Equals(asset.Sha256, hashComparison))throw new InvalidDataException("Ресурс "+theme.Name+" изменён: "+asset.Name);
            if(bytes.Length<22||bytes[0]!=0||bytes[1]!=0||bytes[2]!=1||bytes[3]!=0)throw new InvalidDataException("Неверный ICO: "+asset.Name);
            plan.Changes.Add(new(){Kind=ChangeKind.File,Target="Assets/"+asset.Name,Content=bytes,Description="Классический ресурс: "+asset.Name});
        }
        foreach(var (clsid,role,name) in new[]{("{20D04FE0-3AEA-1069-A2D8-08002B30309D}","computer",""),("{59031A47-3F72-44A7-89C5-5595FE6B30EE}","documents",""),("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}","network",""),("{645FF040-5081-101B-9F08-00AA002F954E}","recycle-empty","empty"),("{645FF040-5081-101B-9F08-00AA002F954E}","recycle-full","full")})
            if(HasIcon(role, out string iconPath))
                foreach(var prefix in new[]{@"HKCU\Software\Classes\CLSID\",@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\"})Set(prefix+clsid+@"\DefaultIcon",name,iconPath);
        plan.Changes.Add(new(){Kind=ChangeKind.Wallpaper,Target="Windows.Wallpaper",ValueKind="Wallpaper",Value=xp?.Manifest.Wallpaper is string wallpaper?SafePath.Under(root,"XP/"+wallpaper).ToUpperInvariant():"",Description="Фон рабочего стола "+theme.Name});
        plan.Changes.Add(new(){Kind=theme.Xp?ChangeKind.XpAppearance:ChangeKind.ClassicAppearance,Target="Windows.ClassicAppearance",ValueKind="ClassicAppearance",Value=ClassicAppearance.Serialize(desired),Description="Палитра, системные шрифты и метрики "+theme.Name});
        plan.Changes.Add(new(){Kind=ChangeKind.File,Target="classic-appearance.json",Content=System.Text.Encoding.UTF8.GetBytes(ClassicAppearance.Serialize(desired)),Description="Состояние Classic для возобновления"});
        if(target!="windows-95"){
            RetroBarHost.AddFiles(plan,content);
            string system=Environment.GetFolderPath(Environment.SpecialFolder.System);
            string explorerLabel = russian ? "Проводник" : "Windows Explorer";
            string notepadLabel = russian ? "Блокнот" : "Notepad";
            foreach(var (label,file) in new[]{(explorerLabel,"explorer.exe"),(notepadLabel,"notepad.exe")}){
                string executable=Path.Combine(file=="explorer.exe"?Environment.GetFolderPath(Environment.SpecialFolder.Windows):system,file);
                if(File.Exists(executable))
                {
                    string? icon = null;
                    if (theme.Xp)
                    {
                        string role = file == "explorer.exe" ? "folder-closed" : "notepad";
                        if (icons.TryGetValue(role, out string? roleFile) || icons.TryGetValue("programs", out roleFile))
                            icon = SafePath.Under(root, "Assets/" + roleFile);
                    }
                    byte[] shortcut = DesktopShortcuts.Create(executable, arguments: "", iconLocation: icon);
                    plan.Changes.Add(new(){Kind=ChangeKind.File,Target="QuickLaunch/"+label+".lnk",Content=shortcut,Description="Быстрый запуск: "+label});
                    if(theme.Xp)plan.Changes.Add(new(){Kind=ChangeKind.File,Target="Pinned/"+label+".lnk",Content=shortcut,Description="Закреплённая рабочая команда XP: "+label});
                }
            }
        }
        return plan;
    }
    private sealed class AssetManifest{public Asset[] Files{get;set;}=[];public Dictionary<string,string> Icons{get;set;}=[];}
    private sealed class Asset{public string Name{get;set;}="";public string Sha256{get;set;}="";}
}
