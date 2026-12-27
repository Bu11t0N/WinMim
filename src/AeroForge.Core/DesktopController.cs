using System.Diagnostics;
using System.Runtime.Versioning;

namespace AeroForge.Core;

[SupportedOSPlatform("windows")]
public sealed class DesktopController
{
    public string Root { get; }
    public string State { get; }
    private readonly TransactionManager transactions;
    public DesktopController(string? root=null,string? state=null)
    {
        Root=Path.GetFullPath(root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AeroForge","DesktopV2"));
        State=Path.GetFullPath(state??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AeroForge","DesktopState"));
        transactions=new(new DesktopBackend(Root),State);
    }
    public static void EnsureLab(bool allowElevated = false)
    {
        var info=WindowsBackend.Inspect();
        if (!info.KnownBase)
            throw new InvalidOperationException(UiText.Format("DesktopController.TheLabRequiresWindows10X64Build", info.Architecture, info.Build, info.Revision));
        if (info.IsAdministrator && !allowElevated)
            throw new InvalidOperationException(UiText.Get("DesktopController.RunWinMimInAStandardSessionWithout"));
    }
    public static string? FindHelper() => new[]
    {
        Path.Combine(AppContext.BaseDirectory, "AeroForge.Cli.exe"),
        Path.Combine(AppContext.BaseDirectory, "cli", "AeroForge.Cli.exe")
    }.FirstOrDefault(File.Exists);

    public bool HasRecoveryWork => History(false).Any(receipt => receipt.Status != "RolledBack");

    public IReadOnlyList<Receipt> History(bool includeEntries=true)=>transactions.History(includeEntries);
    public TaskbarPreferences TaskbarSettings()
    {
        EnsureLab();
        var backend=new DesktopBackend(Root);
        int Number(string name,int fallback)
        {
            var state=backend.Read(new(){Kind=ChangeKind.Registry,Target=DesktopRegistryPolicy.Advanced,ValueName=name});
            return state.Exists&&int.TryParse(state.Value,out int value)?value:fallback;
        }
        var taskbar=backend.Read(new(){Kind=ChangeKind.TaskbarState,Target="Windows.TaskbarState"});
        return new(Number("TaskbarSizeMove",0)==0,(uint.Parse(taskbar.Value!)&1)!=0,
            Number("TaskbarSmallIcons",0)!=0,Number("TaskbarGlomLevel",0),Number("DisablePreviewDesktop",0)==0);
    }
    public static IReadOnlySet<string> UserPreferenceIdentities { get; } =
        TaskbarPreferences.UserSettingIdentities.Concat(DesktopProfile.LanguageBarIdentities).ToHashSet();

    public static Plan BuildTaskbarPlan(TaskbarPreferences preferences)
    {
        preferences.Validate();
        // Same profile, new journal layer: removal still reaches the original settings.
        var plan = new Plan
        {
            ProfileId = "desktop-seven",
            ProfileName = UiText.Get("DesktopController.TaskbarProperties"),
            Exclusive = true,
            Changes = preferences.Changes().ToList(),
            AdoptUserPreferences = UserPreferenceIdentities.ToHashSet()
        };
        return plan;
    }

    public Receipt SetTaskbar(TaskbarPreferences preferences)
    {
        EnsureLab();
        var latest=History(false).FirstOrDefault(r=>r.Status!="RolledBack");
        if(latest?.ProfileId!="desktop-seven")throw new InvalidOperationException(UiText.Get("DesktopController.ApplyAWinMimAppearanceFirst"));
        var plan=BuildTaskbarPlan(preferences);
        var receipt=transactions.Apply(plan,allowProfileUpdate:true,acceptCurrentState:IsSevenRuntimeMutableChange);
        DesktopBackend.NotifySettingsChanged();return receipt;
    }
    public static string OpenShellExecutable => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Open-Shell",
        "StartMenu.exe");

    public Receipt Apply(string style,string wallpaper,string? button,IProgress<string>? progress=null,CancellationToken cancellationToken=default,string? privateIconPack=null,SevenThemePack? sevenPack=null,bool startOpenShell=true)
    {
        EnsureLab();
        string shell=OpenShellExecutable;
        if(!File.Exists(shell))throw new FileNotFoundException(UiText.Get("DesktopController.InstallOpenShellFirst"),shell);
        var plan=DesktopProfile.BuildSeven(Root,style,wallpaper,button,taskbarPreferences:TaskbarSettings(),privateIconPack:privateIconPack,sevenPack:sevenPack);
        var receipt=transactions.Apply(plan,progress,cancellationToken,allowProfileUpdate:true,acceptCurrentState:IsSevenRuntimeMutableChange);
        RefreshShell(shell,progress,startOpenShell);
        return receipt;
    }
    public Receipt Restore(IProgress<string>? progress=null, bool allowElevated = false)
    {
        EnsureLab(allowElevated);
        var latest=History(false).FirstOrDefault(r=>r.Status!="RolledBack") ?? throw new InvalidOperationException(UiText.Get("DesktopController.ThereIsNoActiveAppearanceToRestore"));
        var receipt=transactions.Rollback(latest.FilePath,progress,UserPreferenceIdentities,IsSevenRuntimeMutableChange);
        while(receipt.Status=="RolledBack" && History(false).FirstOrDefault(r=>r.Status!="RolledBack") is {} previous)
            receipt=transactions.Rollback(previous.FilePath,progress,UserPreferenceIdentities,IsSevenRuntimeMutableChange);
        RefreshShell(OpenShellExecutable,progress,startOpenShell:false,stopOpenShell:true);
        return receipt;
    }
    internal Receipt RollbackUpdate(string receiptPath,IProgress<string>? progress)
    {
        EnsureLab();
        var receipt=transactions.Rollback(receiptPath,progress,UserPreferenceIdentities,IsSevenRuntimeMutableChange);
        RefreshShell(OpenShellExecutable,progress,startOpenShell:false,stopOpenShell:true);
        return receipt;
    }
    internal static bool IsSevenRuntimeMutableChange(JournalEntry entry, ValueState state)
    {
        var change = entry.Change;
        if (change.Kind is ChangeKind.Wallpaper or ChangeKind.ClassicAppearance or ChangeKind.XpAppearance)
            return true;
        if (change.Kind == ChangeKind.VisualStyle)
        {
            if (!state.Exists || string.IsNullOrWhiteSpace(state.Value)) return true;
            try
            {
                string stylePath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(VisualStyleState.Decode(state.Value).Path));
                string sevenPacks = Path.GetFullPath(SevenThemePack.UserAssets).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string aero10 = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Resources", "Themes", "Aero10"))
                    .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return stylePath.StartsWith(sevenPacks, StringComparison.OrdinalIgnoreCase)
                    || stylePath.StartsWith(aero10, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
        if (change.Kind != ChangeKind.Registry) return false;
        string target = change.Target;
        if (target.Equals(DesktopRegistryPolicy.Dwm, StringComparison.OrdinalIgnoreCase)
            || target.Equals(@"HKCU\Control Panel\Cursors", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith(@"HKCU\AppEvents\Schemes\", StringComparison.OrdinalIgnoreCase)
            || (target.StartsWith(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\", StringComparison.OrdinalIgnoreCase)
                && target.EndsWith(@"\DefaultIcon", StringComparison.OrdinalIgnoreCase))
            || (target.StartsWith(@"HKCU\Software\Classes\CLSID\", StringComparison.OrdinalIgnoreCase)
                && target.EndsWith(@"\DefaultIcon", StringComparison.OrdinalIgnoreCase)))
            return true;
        if (target.Equals(@"HKCU\Software\OpenShell\StartMenu", StringComparison.OrdinalIgnoreCase)
            && change.ValueName.Equals("ShowedStyle2", StringComparison.OrdinalIgnoreCase))
            return true;
        if (target.Equals(@"HKCU\Software\OpenShell\ClassicExplorer", StringComparison.OrdinalIgnoreCase)
            && change.ValueName.Equals("ShowedToolbar", StringComparison.OrdinalIgnoreCase))
            return true;
        if ((target.Equals(DesktopRegistryPolicy.ClassicExplorerToolbarExt, StringComparison.OrdinalIgnoreCase)
                || target.Equals(DesktopRegistryPolicy.ClassicExplorerBhoExt, StringComparison.OrdinalIgnoreCase))
            && change.ValueName.Equals("Flags", StringComparison.OrdinalIgnoreCase))
            return true;
        if (target.Equals(DesktopRegistryPolicy.Shell, StringComparison.OrdinalIgnoreCase)
            && change.ValueName.Equals("AutoStart", StringComparison.OrdinalIgnoreCase))
            return true;
        if (target.Equals(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", StringComparison.OrdinalIgnoreCase)
            && change.ValueName is "EnableTransparency" or "AppsUseLightTheme" or "SystemUsesLightTheme")
            return true;
        if (target.Equals(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes", StringComparison.OrdinalIgnoreCase)
            && change.ValueName.Equals("CurrentTheme", StringComparison.OrdinalIgnoreCase))
            return true;
        if (target.Equals(DesktopRegistryPolicy.Advanced, StringComparison.OrdinalIgnoreCase)
            && change.ValueName is "ShowStatusBar" or "ShowTaskViewButton" or "TaskbarSmallIcons" or "TaskbarGlomLevel" or "MMTaskbarGlomLevel" or "TaskbarSizeMove" or "DisablePreviewDesktop" or "LaunchTo")
            return true;
        return false;
    }
    internal static void ClearExplorerIconCache()
    {
        try
        {
            string explorerCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Explorer");
            if (!Directory.Exists(explorerCache)) return;
            int deleted = 0;
            int failed = 0;
            foreach (string file in Directory.EnumerateFiles(explorerCache, "iconcache_*.db"))
            {
                try { File.Delete(file); deleted++; }
                catch { failed++; }
            }
            if (deleted > 0 || failed > 0)
                WinMimLog.Info("Explorer", $"Cleared icon cache: deleted={deleted}, locked={failed}");
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("Explorer", "Failed to clear icon cache.", ex);
        }
    }
    public static async Task RestartExplorerAsync()
    {
        StopExplorer();
        await EnsureExplorerStartedAsync();
    }
    public static async Task EnsureExplorerStartedAsync()
    {
        int session = Process.GetCurrentProcess().SessionId;
        string executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        bool HasExplorerInSession()
        {
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                using (p)
                    try { if (p.SessionId == session && !TryGetHasExited(p)) return true; }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
            }
            return false;
        }
        bool HasTrayWindowInSession()
        {
            IntPtr tray = FindWindowW("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return false;
            GetWindowThreadProcessId(tray, out uint pid);
            if (pid == 0) return false;
            try
            {
                using var proc = Process.GetProcessById(checked((int)pid));
                return proc.SessionId == session && !TryGetHasExited(proc);
            }
            catch { return false; }
        }

        if (HasTrayWindowInSession()) return;

        bool launchedManually = false;
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(250);
            if (HasTrayWindowInSession())
            {
                WinMimLog.Info("Explorer", $"Shell_TrayWnd ready after {(i + 1) * 250} ms (manualStart={launchedManually}).");
                return;
            }
            if (i == 11 && !launchedManually && !HasExplorerInSession())
            {
                if (WindowsBackend.Inspect().IsAdministrator)
                {
                    WinMimLog.Warn("Explorer", "No explorer.exe in session after 3s, skipping manual start because current token is elevated.");
                }
                else
                {
                    WinMimLog.Info("Explorer", "No explorer.exe detected after 3s; launching explorer.exe manually.");
                    Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true })?.Dispose();
                    launchedManually = true;
                }
            }
        }
        WinMimLog.Warn("Explorer", $"Timed out waiting for Shell_TrayWnd (hasExplorer={HasExplorerInSession()}).");
    }
    internal static void StopExplorer()
    {
        EnsureLab();
        StopOwnedExplorer();
    }
    internal static bool TryGetHasExited(Process process)
    {
        try { return process.HasExited; }
        catch (InvalidOperationException) { return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
    private static bool IsProcessAliveByPid(string name, int pid)
    {
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                if (p.Id == pid) return true;
            }
        }
        return false;
    }
    internal static void StopOwnedExplorer()
    {
        int session = Process.GetCurrentProcess().SessionId;
        string executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        foreach (var process in Process.GetProcessesByName("explorer"))
        {
            using (process)
            {
                int pid;
                int procSession;
                try
                {
                    pid = process.Id;
                    procSession = process.SessionId;
                }
                catch (InvalidOperationException) { continue; }
                catch (System.ComponentModel.Win32Exception) { continue; }

                if (procSession != session) continue;
                string? imagePath;
                try { imagePath = WindowsProcessInfo.ImagePath(pid); }
                catch (InvalidOperationException) { continue; }
                catch (System.ComponentModel.Win32Exception) { continue; }

                if (!string.Equals(imagePath, executable, StringComparison.OrdinalIgnoreCase)) continue;
                if (TryGetHasExited(process)) continue;

                try
                {
                    process.Kill();
                    if (!process.WaitForExit(8000)) throw new IOException(UiText.Get("DesktopController.ExplorerIsStillClosingModuleUnloadHas"));
                    WinMimLog.Info("Explorer", $"Terminated Explorer PID={pid}.");
                }
                catch (InvalidOperationException)
                {
                    WinMimLog.Info("Explorer", $"Explorer PID={pid} already exited.");
                }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5)
                {
                    Thread.Sleep(250);
                    if (!IsProcessAliveByPid("explorer", pid))
                        WinMimLog.Info("Explorer", $"Explorer PID={pid} already exited during teardown.");
                    else
                        WinMimLog.Warn("Explorer", $"Skipping inaccessible Explorer PID={pid} (Access Denied).");
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    if (!IsProcessAliveByPid("explorer", pid) || TryGetHasExited(process))
                        continue;
                    throw;
                }
            }
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string className, string? windowName);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    internal static bool IsOpenShellRunning(string? shell = null)
    {
        string target = Path.GetFullPath(shell ?? OpenShellExecutable);
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcessesByName("StartMenu"))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId != session || TryGetHasExited(process)) continue;
                    string? image = WindowsProcessInfo.ImagePath(process.Id);
                    if (image is null || string.Equals(Path.GetFullPath(image), target, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        return false;
    }

    public static void EnsureOpenShellStarted(string? shell = null, IProgress<string>? progress = null)
    {
        string target = shell ?? OpenShellExecutable;
        if (!File.Exists(target)) return;
        try
        {
            if (IsOpenShellRunning(target))
            {
                using var reload = Process.Start(new ProcessStartInfo(target, "-reloadsettings")
                {
                    WorkingDirectory = Path.GetDirectoryName(target)!,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                reload?.WaitForExit(2000);
                return;
            }
            // StartMenu.exe ignores -reloadsettings when no live instance holds its desktop mutex.
            Process.Start(new ProcessStartInfo(target)
            {
                WorkingDirectory = Path.GetDirectoryName(target)!,
                UseShellExecute = false,
                CreateNoWindow = true
            })?.Dispose();
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (!IsOpenShellRunning(target) && DateTime.UtcNow < deadline)
                Thread.Sleep(100);
        }
        catch (Exception error)
        {
            progress?.Report(UiText.Get("DesktopController.SettingsWereSavedShellRefresh") + error.Message);
        }
    }

    public static void StopOpenShell(string? shell = null)
    {
        string target = shell ?? OpenShellExecutable;
        int session = Process.GetCurrentProcess().SessionId;
        if (File.Exists(target) && IsOpenShellRunning(target))
        {
            try
            {
                using var exit = Process.Start(new ProcessStartInfo(target, "-exit")
                {
                    WorkingDirectory = Path.GetDirectoryName(target)!,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                exit?.WaitForExit(3000);
            }
            catch { }
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (IsOpenShellRunning(target) && DateTime.UtcNow < deadline)
                Thread.Sleep(100);
        }
        foreach (var process in Process.GetProcessesByName("StartMenu"))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId != session || TryGetHasExited(process)) continue;
                    string? image = WindowsProcessInfo.ImagePath(process.Id);
                    if (image is null || string.Equals(Path.GetFullPath(image), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    {
                        process.Kill();
                        process.WaitForExit(3000);
                    }
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
    }

    private static void RefreshShell(string shell,IProgress<string>? progress,bool startOpenShell=true,bool stopOpenShell=false)
    {
        // A committed transaction remains committed if a component can't refresh.
        try
        {
            if (stopOpenShell) StopOpenShell(shell);
            DesktopBackend.NotifySettingsChanged();
            DesktopIconOverrides.Refresh();
            try { XpDesktopResources.RefreshCursors(); } catch { }
            if (startOpenShell && !stopOpenShell) EnsureOpenShellStarted(shell, progress);
        }
        catch(Exception error){progress?.Report(UiText.Get("DesktopController.SettingsWereSavedShellRefresh")+error.Message);}
    }
}
