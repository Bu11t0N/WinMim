using System.Diagnostics;
using System.Runtime.Versioning;

namespace AeroForge.Core;

public sealed record SetupCheck(string Name, bool Ready, string Detail);
public sealed record SevenSetupResult(string ShellReceipt, string DesktopReceipt);

[SupportedOSPlatform("windows")]
public sealed class SevenSetup
{
    private readonly ContentStore store;
    private readonly Catalog catalog;
    private readonly DesktopController desktop;
    private readonly TransactionManager transactions;
    private readonly ShellHost host;
    private readonly string hostRoot;
    public SevenThemePack? SevenPack { get; }
    public string Style { get; }
    public string Wallpaper { get; }
    public string? Button { get; }
    public string? IconPack { get; }
    private readonly string? displayProvider;
    public string? DisplayProvider=>displayProvider;

    public SevenSetup(string content, string? hostRoot=null, string? state=null, string? assets=null, string? button=null)
    {
        store=new(content); catalog=store.Load();
        string appData=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AeroForge");
        this.hostRoot=hostRoot??Path.Combine(appData,"Host");
        transactions=new(new WindowsBackend(this.hostRoot),state??Path.Combine(appData,"State"));
        host=new(this.hostRoot,catalog); desktop=new();
        bool defaultAssets=assets==null;
        SevenPack = defaultAssets ? SevenThemePack.TryReadDefault(content) : null;
        assets??=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Resources","Themes","Aero10");
        string privateStyle=@"C:\AeroForgeLab\PrivateAssets\SevenTheme\W7Aero-Redstone\style.msstyles";
        Style = defaultAssets && SevenPack is not null ? SevenPack.StylePath
            : defaultAssets && File.Exists(privateStyle) ? privateStyle
            : Path.Combine(assets, "Seven", "aero10_seven.msstyles");
        Wallpaper = defaultAssets && SevenPack?.WallpaperPath is not null ? SevenPack.WallpaperPath
            : Path.Combine(assets, "Wallpapers", "img0.png");
        string? packButton = defaultAssets ? SevenPack?.StartButtonPath : null;
        string candidate = button ?? packButton ?? @"C:\AeroForgeLab\Aero10Source\Extras\Start buttons\7 mid (big top-bottom taskbar)\6805.png";
        Button = File.Exists(candidate) ? candidate : null;
        string icons=Directory.Exists(@"C:\AeroForgeLab\PrivateAssets\SevenIconsFull")?@"C:\AeroForgeLab\PrivateAssets\SevenIconsFull":@"C:\AeroForgeLab\PrivateAssets\SevenIcons";
        IconPack = defaultAssets && SevenPack?.IconPackDirectory is not null ? SevenPack.IconPackDirectory
            : File.Exists(Path.Combine(icons,"manifest.json")) ? icons : null;
        string provider=@"C:\AeroForgeLab\PrivateAssets\DisplayProvider\display.dll";
        displayProvider=File.Exists(provider)?provider:null;
    }

    private static bool Owns(Receipt receipt) => receipt.ProfileId == "seven";
    public bool HasRecoveryWork => desktop.HasRecoveryWork
        || transactions.History(false).Any(receipt => Owns(receipt) && receipt.Status != "RolledBack")
        || new MachineSeven().HasRecoveryWorkFor(MachineSeven.DefaultProfileId);

    public async Task RestoreAsync(IProgress<string>? progress = null, bool allowElevated = false)
    {
        DesktopController.EnsureLab(allowElevated);
        using var operation = await ClassicOperationLock.AcquireAsync(Classic95Setup.Data);
        if (!HasRecoveryWork) return;
        if (Classic95Setup.HasRecoveryWork)
            throw new InvalidOperationException(UiText.Get("SevenSetup.RestoreXPOrClassicFirst"));

        WinMimLog.Info("SevenSetup", $"Starting Windows 7 Restore (allowElevated={allowElevated}).");
        // Preserve the per-user journals if the system settings still need restoration.
        DesktopController.StopOpenShell();
        var machine = new MachineSeven();
        if (machine.HasRecoveryWorkFor(MachineSeven.DefaultProfileId))
            await machine.RestoreElevatedAsync(MachineSeven.DefaultProfileId);

        await host.WithDesktopStoppedAsync(async () =>
        {
            await host.StopAsync();
            RollbackOwnedShell(transactions, progress);
            DesktopController.ClearExplorerIconCache();
        }, allowElevated: allowElevated);
        if (desktop.HasRecoveryWork && desktop.Restore(progress, allowElevated).Status != "RolledBack")
            throw new IOException(UiText.Get("SevenSetup.Windows7RecoveryNeedsAJournalReview"));
        DesktopBackend.NotifySettingsChanged();
        RestartStartMenuExperienceHost();
        try { new WindowsBackend(hostRoot).CleanupRetiredModules(); } catch { }
        try { new WindowsBackend(desktop.Root).CleanupRetiredModules(); } catch { }
        WinMimLog.Info("SevenSetup", "Windows 7 Restore completed.");
    }

    public SetupCheck[] Check()
    {
        var result=new List<SetupCheck>();
        if(Classic95Setup.HasRecoveryWork)result.Add(new(UiText.Get("SevenSetup.ClassicAppearance"),false,UiText.Get("SevenSetup.RestoreThePreviousAppearanceFirst")));
        try { DesktopController.EnsureLab(); result.Add(new("Windows",true,UiText.Get("SevenSetup.Windows10X64LabStandardUser"))); }
        catch(InvalidOperationException error){result.Add(new("Windows",false,error.Message));}
        result.Add(new(UiText.Get("SevenSetup.WinMimHelper"), DesktopController.FindHelper() != null, UiText.Get("SevenSetup.IfMissingRepairTheMSIInstallation")));
        var errors=store.VerifyAll(catalog);
        result.Add(new(UiText.Get("SevenSetup.SevenModules"),errors.Length==0,errors.Length==0?UiText.Get("SevenSetup.ChecksumsMatch"):string.Join("; ",errors)));
        void CheckDependency(string name, Func<bool> ready)
        {
            try { result.Add(new(name, ready(), UiText.Get("SevenSetup.UsePrepareTheme"))); }
            catch (Exception error) when (error is IOException or InvalidOperationException)
            { result.Add(new(name, false, error.Message)); }
        }
        CheckDependency("Open-Shell", ThemePreparation.OpenShellReady);
        CheckDependency("SecureUxTheme", () => ThemePreparation.SecureUxReady(store.Root));
        bool glass=ThemePreparation.OpenGlassProcessRunning();
        result.Add(new("OpenGlass",glass,glass?UiText.Get("SevenSetup.TheComponentIsRunning"):UiText.Get("SevenSetup.UsePrepareTheme")));
        if (!HasRecoveryWork && SevenThemePack.NeedsOfficialPackUpdate(store.Root))
            result.Add(new(UiText.Get("SevenSetup.Windows7Theme"), false, UiText.Get("ThemePreparation.SevenPackUpdateAvailable")));
        else
            result.Add(new(UiText.Get("SevenSetup.Windows7Theme"), File.Exists(Style) && File.Exists(Wallpaper) && Button != null,
                UiText.Get("SevenSetup.ACompatibleStyleWallpaperAndStartButton")));
        Plan plan;
        try{plan=new ProfilePlanner(store,catalog).Build("seven",privateIconPack:IconPack,privateDisplayProvider:displayProvider);}
        catch(Exception error){result.Add(new(UiText.Get("SevenSetup.IconPack"),false,error.Message));return result.ToArray();}
        result.Add(new(UiText.Get("SevenSetup.Windows7Icons"),true,IconPack==null?UiText.Get("SevenSetup.NoPersonalPackIsConfiguredDefaultIcons"):UiText.Get("SevenSetup.TheExternalPackPassedSHA256Verification")));
        result.Add(new(UiText.Get("SevenSetup.SevenProfile"),plan.Blockers.Count==0,string.Join("; ",plan.Blockers)));
        bool foreign=false;
        foreach(var process in Process.GetProcessesByName("windhawk"))
            using(process)
                try { if(!string.Equals(WindowsProcessInfo.ImagePath(process.Id),host.Executable,StringComparison.OrdinalIgnoreCase))foreign=true; }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
        result.Add(new(UiText.Get("SevenSetup.Engine"),!foreign,foreign?UiText.Get("SevenSetup.StopTheOtherWindhawkInstanceFirst"):UiText.Get("SevenSetup.NoConflictingInstances")));
        try{result.Add(new(UiText.Get("SevenSetup.SystemSettings"),true,MachineSeven.IsConfigured(MachineSeven.DefaultProfileId)?UiText.Get("SevenSetup.ClassicVolumeAndActionCenterSettingsAre"):UiText.Get("SevenSetup.WindowsMayAskForAdministratorApprovalTo")));}
        catch(Exception error){result.Add(new(UiText.Get("SevenSetup.SystemSettings"),false,error.Message));}
        bool glassCapable = DetectAeroGlassCapability(out string glassReason);
        if (!glassCapable)
            WinMimLog.Warn("SevenSetup", "Aero Glass capability warning: " + glassReason);
        result.Add(new(UiText.Get("SevenSetup.AeroGlassHint"), true,
            glassCapable ? UiText.Get("SevenSetup.AeroGlassReady") : glassReason));
        return result.ToArray();
    }

    private static bool DetectAeroGlassCapability(out string reason)
    {
        try
        {
            if (DwmIsCompositionEnabled(out bool enabled) >= 0 && !enabled)
            {
                reason = UiText.Get("SevenSetup.AeroGlassDisabled");
                return false;
            }
            using var clsKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (clsKey is not null)
            {
                bool sawBasicOrSoftware = false;
                bool sawRealGpu = false;
                foreach (string subName in clsKey.GetSubKeyNames())
                {
                    if (subName.Length != 4 || !subName.All(char.IsDigit)) continue;
                    using var sub = clsKey.OpenSubKey(subName);
                    if (sub is null) continue;
                    string desc = sub.GetValue("DriverDesc") as string ?? "";
                    if (desc.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)
                        || desc.Contains("Basic Render", StringComparison.OrdinalIgnoreCase))
                    {
                        sawBasicOrSoftware = true;
                        continue;
                    }
                    if (desc.Contains("VMware SVGA", StringComparison.OrdinalIgnoreCase))
                    {
                        object? accel = sub.GetValue("Enable3D") ?? sub.GetValue("HardwareAcceleration");
                        if (accel is int i && i == 0)
                        {
                            sawBasicOrSoftware = true;
                            continue;
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(desc))
                        sawRealGpu = true;
                }
                if (sawBasicOrSoftware && !sawRealGpu)
                {
                    reason = UiText.Get("SevenSetup.AeroGlassNo3D");
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("SevenSetup", "Could not inspect Aero Glass capability.", ex);
        }
        reason = "";
        return true;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmIsCompositionEnabled([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] out bool pfEnabled);

    private static void RestartStartMenuExperienceHost()
    {
        try
        {
            int currentSession = Process.GetCurrentProcess().SessionId;
            foreach (var proc in Process.GetProcessesByName("StartMenuExperienceHost"))
            {
                using (proc)
                {
                    try
                    {
                        if (proc.SessionId == currentSession)
                            proc.Kill();
                    }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (InvalidOperationException) { }
                }
            }
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("SevenSetup", "Could not restart StartMenuExperienceHost for Jump List theme refresh.", ex);
        }
    }

    internal static bool IsSevenShellRuntimeMutableFile(JournalEntry entry, ValueState state)
    {
        if (entry.Change.Kind != ChangeKind.File)
            return false;
        string target = entry.Change.Target.Replace('\\', '/');
        if (target.StartsWith("Data/Engine/Mods/", StringComparison.OrdinalIgnoreCase)
            && target.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
            return true;
        return target.Equals("Data/settings.ini", StringComparison.OrdinalIgnoreCase);
    }

    internal static Receipt ApplyShellPlan(TransactionManager tx, Plan plan, IProgress<string>? progress = null, CancellationToken token = default) =>
        tx.Apply(plan, progress, token, allowProfileUpdate: true, acceptCurrentState: IsSevenShellRuntimeMutableFile);

    internal static void RollbackOwnedShell(TransactionManager tx, IProgress<string>? progress = null) =>
        tx.RollbackOwned(progress, Owns, acceptCurrentState: IsSevenShellRuntimeMutableFile);

    internal static Receipt RollbackShellReceipt(TransactionManager tx, string receiptPath, IProgress<string>? progress = null) =>
        tx.Rollback(receiptPath, progress, acceptCurrentState: IsSevenShellRuntimeMutableFile);

    internal static async Task RollbackFailedApplyMachineStateAsync(
        MachineSeven machine,
        string profileId,
        IReadOnlySet<string> previousMachineIds,
        Exception original,
        List<Exception> recoveryErrors,
        Func<string, Task>? elevatedReceiptRollbackRunner = null)
    {
        if (original is MachineOperationTimeoutException { Quiescent: false })
        {
            recoveryErrors.Add(new IOException("Elevated machine settings helper is still running; rollback skipped to avoid racing a live writer.", original));
            return;
        }
        try
        {
            await machine.RollbackNewReceiptsElevatedAsync(profileId, previousMachineIds, elevatedReceiptRollbackRunner);
        }
        catch (Exception error)
        {
            recoveryErrors.Add(error);
        }
    }

    internal static async Task RollbackFailedApplyDomainsAsync(
        Exception original,
        bool wasRunning,
        Func<Action, Task> stopEngineAndRollbackShellAsync,
        Func<List<Exception>, Task> rollbackMachineAsync,
        Action<List<Exception>> rollbackDesktop,
        Action restartEngine,
        Action<List<Exception>>? stopOpenShell = null)
    {
        var recoveryErrors = new List<Exception>();
        if (stopOpenShell is not null)
            stopOpenShell(recoveryErrors);
        bool engineStopped = false;
        try
        {
            await stopEngineAndRollbackShellAsync(() => engineStopped = true);
        }
        catch (Exception error)
        {
            if (!engineStopped)
                recoveryErrors.Add(new IOException(UiText.Get("SevenSetup.TheEngineDidNotStopFilesWere"), error));
            else
                recoveryErrors.Add(error);
        }
        // MachineSeven is an independent recovery domain: always attempt state-aware rollback (guarded by quiescence).
        await rollbackMachineAsync(recoveryErrors);
        rollbackDesktop(recoveryErrors);
        if (engineStopped && wasRunning && recoveryErrors.Count == 0)
        {
            try { restartEngine(); }
            catch (Exception restartError) when (restartError is FileNotFoundException or InvalidDataException)
            {
                WinMimLog.Warn("SevenSetup", "Skipping previous engine restart after rollback because staged files do not match current catalog.", restartError);
            }
            catch (Exception restartError) { recoveryErrors.Add(restartError); }
        }
        if (recoveryErrors.Count != 0)
            throw new AggregateException(UiText.Get("SevenSetup.ApplyDidNotFinishReviewTheRecovery"), new[] { original }.Concat(recoveryErrors));
    }

    public async Task<SevenSetupResult> ApplyAsync(bool restartExplorer,IProgress<string>? progress=null,CancellationToken cancellationToken=default)
    {
        DesktopController.EnsureLab();
        using var operation = await ClassicOperationLock.AcquireAsync(Classic95Setup.Data, cancellationToken);
        var blockers=Check().Where(c=>!c.Ready).ToArray();
        if(blockers.Length!=0)throw new InvalidOperationException(string.Join("\n",blockers.Select(c=>c.Name+": "+c.Detail)));
        WinMimLog.Info("SevenSetup", $"Starting Windows 7 Apply (restartExplorer={restartExplorer}, style={Style}).");
        bool wasRunning=host.IsRunning();
        Receipt? shellReceipt=null; Receipt? desktopReceipt=null;
        var machine = new MachineSeven();
        var previousMachineIds = machine.ReceiptIds(MachineSeven.DefaultProfileId);
        bool machineChanged=false;
        var previousDesktopIds=desktop.History(false).Select(r=>r.Id).ToHashSet();
        var previousShellIds=transactions.History(false).Select(r=>r.Id).ToHashSet();
        progress?.Report(UiText.Get("SevenSetup.16StoppingTheEngine"));
        DesktopController.StopOpenShell();
        if (wasRunning)
            await host.WithDesktopStoppedAsync(host.StopAsync);
        else
            await host.StopAsync();
        try
        {
            progress?.Report(UiText.Get("SevenSetup.56SevenSystemSettings"));
            machineChanged=await machine.EnsureConfiguredAsync(MachineSeven.DefaultProfileId, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(UiText.Get("SevenSetup.26PreparingSevenModules"));
            shellReceipt=ApplyShellPlan(transactions,new ProfilePlanner(store,catalog).Build("seven",autostart:true,hostExecutable:host.Executable,privateIconPack:IconPack,privateDisplayProvider:displayProvider,resumeLauncher:ProfilePlanner.FindController()),progress,cancellationToken);
            progress?.Report(UiText.Get("SevenSetup.36ApplyingTheThemeStartMenu"));
            desktopReceipt=desktop.Apply(Style,Wallpaper,Button,progress,cancellationToken,privateIconPack:IconPack,sevenPack:SevenPack,startOpenShell:false);
            cancellationToken.ThrowIfCancellationRequested();
            // Resource hooks must already be active before Explorer builds taskbar/icon state.
            progress?.Report(UiText.Get("SevenSetup.46StartingModules"));
            if (restartExplorer)
            {
                progress?.Report(UiText.Get("SevenSetup.66RefreshingExplorer"));
                await host.WithDesktopStoppedAsync(() =>
                {
                    DesktopController.ClearExplorerIconCache();
                    return Task.CompletedTask;
                }, afterTransition: () =>
                {
                    host.Start();
                    return Task.CompletedTask;
                });
                await host.WaitForExplorerAsync(TimeSpan.FromSeconds(45), cancellationToken);
            }
            else
            {
                DesktopController.ClearExplorerIconCache();
                host.Start();
                await host.WaitForExplorerAsync(TimeSpan.FromSeconds(45), cancellationToken);
            }
            DesktopController.EnsureOpenShellStarted(progress: progress);
            DesktopBackend.SyncLiveTaskbarAutoHide(TaskbarPreferences.LoadSaved(desktop.Root).AutoHide);
            DesktopBackend.NotifySettingsChanged();
            RestartStartMenuExperienceHost();
            DesktopBackend.SyncLiveLegacyLanguageBar();
            DesktopIconOverrides.Refresh();
            cancellationToken.ThrowIfCancellationRequested();
            WinMimLog.Info("SevenSetup", $"Windows 7 Apply completed (shell={shellReceipt.Id}, desktop={desktopReceipt.Id}, machineChanged={machineChanged}).");
            return new(shellReceipt.FilePath,desktopReceipt.FilePath);
        }
        catch(Exception original)
        {
            WinMimLog.Error("SevenSetup", "Windows 7 Apply failed; starting rollback.", original);
            await RollbackFailedApplyDomainsAsync(
                original,
                wasRunning,
                stopEngineAndRollbackShellAsync: markEngineStopped => host.WithDesktopStoppedAsync(async () =>
                {
                    await host.StopAsync();
                    markEngineStopped();
                    if (shellReceipt != null && !previousShellIds.Contains(shellReceipt.Id))
                    {
                        var restored = RollbackShellReceipt(transactions, shellReceipt.FilePath, progress);
                        if (restored.Status != "RolledBack")
                            throw new IOException(UiText.Get("SevenSetup.ModuleRecoveryHasConflicts"));
                    }
                }),
                rollbackMachineAsync: recoveryErrors =>
                    RollbackFailedApplyMachineStateAsync(machine, MachineSeven.DefaultProfileId, previousMachineIds, original, recoveryErrors),
                rollbackDesktop: recoveryErrors =>
                {
                    if (desktopReceipt != null && !previousDesktopIds.Contains(desktopReceipt.Id))
                    {
                        try
                        {
                            var restored = desktop.RollbackUpdate(desktopReceipt.FilePath, progress);
                            if (restored.Status != "RolledBack")
                                throw new IOException(UiText.Get("SevenSetup.AppearanceRecoveryHasConflicts"));
                        }
                        catch (Exception error) { recoveryErrors.Add(error); }
                    }
                },
                restartEngine: () => host.Start(),
                stopOpenShell: recoveryErrors =>
                {
                    try { DesktopController.StopOpenShell(); }
                    catch (Exception error) { recoveryErrors.Add(error); }
                });
            throw;
        }
    }
}
