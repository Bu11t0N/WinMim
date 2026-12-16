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
    public Receipt SetTaskbar(TaskbarPreferences preferences)
    {
        EnsureLab();preferences.Validate();
        var latest=History(false).FirstOrDefault(r=>r.Status!="RolledBack");
        if(latest?.ProfileId!="desktop-seven")throw new InvalidOperationException(UiText.Get("DesktopController.ApplyAWinMimAppearanceFirst"));
        // Same profile, new journal layer: removal still reaches the original settings.
        var plan=new Plan{ProfileId="desktop-seven",ProfileName=UiText.Get("DesktopController.TaskbarProperties"),Exclusive=true,Changes=preferences.Changes().ToList()};
        plan.AdoptUserPreferences=TaskbarPreferences.UserSettingIdentities.ToHashSet();
        var receipt=transactions.Apply(plan,allowProfileUpdate:true);
        DesktopBackend.NotifySettingsChanged();return receipt;
    }
    public Receipt Apply(string style,string wallpaper,string? button,IProgress<string>? progress=null,CancellationToken cancellationToken=default,string? privateIconPack=null)
    {
        EnsureLab();
        string shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Open-Shell","StartMenu.exe");
        if(!File.Exists(shell))throw new FileNotFoundException(UiText.Get("DesktopController.InstallOpenShellFirst"),shell);
        var plan=DesktopProfile.BuildSeven(Root,style,wallpaper,button,taskbarPreferences:TaskbarSettings(),privateIconPack:privateIconPack);
        var receipt=transactions.Apply(plan,progress,cancellationToken,allowProfileUpdate:true);
        RefreshShell(shell,progress);
        return receipt;
    }
    public Receipt Restore(IProgress<string>? progress=null, bool allowElevated = false)
    {
        EnsureLab(allowElevated);
        var latest=History(false).FirstOrDefault(r=>r.Status!="RolledBack") ?? throw new InvalidOperationException(UiText.Get("DesktopController.ThereIsNoActiveAppearanceToRestore"));
        var receipt=transactions.Rollback(latest.FilePath,progress,TaskbarPreferences.UserSettingIdentities);
        while(receipt.Status=="RolledBack" && History(false).FirstOrDefault(r=>r.Status!="RolledBack") is {} previous)
            receipt=transactions.Rollback(previous.FilePath,progress,TaskbarPreferences.UserSettingIdentities);
        RefreshShell(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Open-Shell","StartMenu.exe"),progress);
        return receipt;
    }
    internal Receipt RollbackUpdate(string receiptPath,IProgress<string>? progress)
    {
        EnsureLab();
        var receipt=transactions.Rollback(receiptPath,progress,TaskbarPreferences.UserSettingIdentities);
        RefreshShell(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Open-Shell","StartMenu.exe"),progress);
        return receipt;
    }
    public static async Task RestartExplorerAsync()
    {
        StopExplorer();
        await EnsureExplorerStartedAsync();
    }
    internal static async Task EnsureExplorerStartedAsync()
    {
        int session=Process.GetCurrentProcess().SessionId;
        string executable=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        bool HasExplorerInSession()
        {
            foreach(var p in Process.GetProcessesByName("explorer"))
            {
                using(p)
                    try { if(!p.HasExited && p.SessionId==session)return true; }
                    catch(InvalidOperationException) { }
                    catch(System.ComponentModel.Win32Exception) { }
            }
            return false;
        }
        for(int i=0;i<12;i++)
        {
            await Task.Delay(250);
            if(HasExplorerInSession())return;
        }
        if(!HasExplorerInSession())Process.Start(new ProcessStartInfo(executable){UseShellExecute=true})?.Dispose();
    }
    internal static void StopExplorer()
    {
        EnsureLab();
        StopOwnedExplorer();
    }
    internal static void StopOwnedExplorer()
    {
        int session=Process.GetCurrentProcess().SessionId;
        string executable=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        foreach(var process in Process.GetProcessesByName("explorer"))
        {
            using(process)
            try
            {
                if(process.HasExited)continue;
                if(process.SessionId==session && string.Equals(WindowsProcessInfo.ImagePath(process.Id),executable,StringComparison.OrdinalIgnoreCase))
                {
                    process.Kill();
                    if(!process.WaitForExit(8000))throw new IOException(UiText.Get("DesktopController.ExplorerIsStillClosingModuleUnloadHas"));
                }
            }
            catch(InvalidOperationException)when(process.HasExited){}
            catch(System.ComponentModel.Win32Exception)when(process.HasExited){}
        }
    }
    private static void RefreshShell(string shell,IProgress<string>? progress)
    {
        // A committed transaction remains committed if a component can't refresh.
        try
        {
            DesktopBackend.NotifySettingsChanged();
            DesktopIconOverrides.Refresh();
            if(File.Exists(shell))Process.Start(new ProcessStartInfo(shell,"-reloadsettings"){UseShellExecute=false,CreateNoWindow=true})?.Dispose();
        }
        catch(Exception error){progress?.Report(UiText.Get("DesktopController.SettingsWereSavedShellRefresh")+error.Message);}
    }
}
