using System.Diagnostics;
using System.Runtime.Versioning;
namespace AeroForge.Core;

[SupportedOSPlatform("windows")]
public sealed class Classic95Setup
{
    private readonly ContentStore? store;
    private readonly string content;
    private readonly Catalog? catalog;
    private readonly TransactionManager shellTransactions,desktopTransactions;
    private readonly TransactionManager panelTransactions;
    private readonly TransactionManager retroBarThemesTransactions;
    private readonly TransactionManager themeFilesTransactions;
    private readonly ShellHost host;
    private readonly string root;
    private readonly Func<bool,Task> switchSession;
    public static string Data=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AeroForge");
    public Classic95Setup(string content,Func<bool,Task>? switchSession=null)
        : this(content, switchSession, recoveryOnly: false) { }

    public static Classic95Setup ForRecovery(string? content = null) => new(content ?? "", null, recoveryOnly: true);

    private Classic95Setup(string content, Func<bool,Task>? switchSession, bool recoveryOnly)
    {
        this.switchSession=switchSession??(restore=>new ClassicSession(ClassicSession.ActiveSession).ElevatedAsync(restore));
        this.content = content;
        if (content.Length != 0)
        {
            store = new(content);
            try { catalog = store.Load(); }
            catch (Exception error) when (recoveryOnly && error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
        }
        root = Path.Combine(Data, "Classic95");
        host = new(Path.Combine(Data, "Host"), catalog ?? new());
        shellTransactions=new(new WindowsBackend(Path.Combine(Data,"Host")),Path.Combine(Data,"State"));
        desktopTransactions=new(new DesktopBackend(root,preserveStyleMetrics:true),Path.Combine(Data,"Classic95State"));
        panelTransactions=new(new RetroBarSettingsBackend(RetroBarHost.SettingsPath),Path.Combine(Data,"ClassicPanelState"));
        retroBarThemesTransactions=new(new WindowsBackend(RetroBarHost.ThemesDirectory),Path.Combine(Data,"ClassicRetroBarThemesState"));
        themeFilesTransactions=new(new WindowsBackend(XpThemesCatalog.UserThemesDirectory),Path.Combine(Data,"ClassicThemesState"));
    }
    public static bool IsActive=>Directory.Exists(Path.Combine(Data,"Classic95State")) && new TransactionManager(new DesktopBackend(Path.Combine(Data,"Classic95")),Path.Combine(Data,"Classic95State")).History(false).Any(r=>r.Status!="RolledBack");
    public static string? ActiveTarget=>Directory.Exists(Path.Combine(Data,"Classic95State"))?new TransactionManager(new DesktopBackend(Path.Combine(Data,"Classic95")),Path.Combine(Data,"Classic95State")).History(false).Where(r=>r.Status!="RolledBack").Select(r=>ClassicThemes.FromReceipt(r.ProfileId)).FirstOrDefault():null;
    private static string OperationPath => SafePath.Under(Data, "classic-transition.json");

    public static bool HasRecoveryWork =>
        File.Exists(OperationPath)
        || IsActive
        || new TransactionManager(new WindowsBackend(Path.Combine(Data, "Host")), Path.Combine(Data, "State"))
            .History(false).Any(receipt => receipt.Status != "RolledBack" && receipt.ProfileId is "windows95" or "windowsxp")
        || new TransactionManager(new RetroBarSettingsBackend(RetroBarHost.SettingsPath), Path.Combine(Data, "ClassicPanelState"))
            .History(false).Any(receipt => receipt.Status != "RolledBack")
        || new TransactionManager(new WindowsBackend(RetroBarHost.ThemesDirectory), Path.Combine(Data, "ClassicRetroBarThemesState"))
            .History(false).Any(receipt => receipt.Status != "RolledBack")
        || new TransactionManager(new WindowsBackend(XpThemesCatalog.UserThemesDirectory), Path.Combine(Data, "ClassicThemesState"))
            .History(false).Any(receipt => receipt.Status != "RolledBack")
        || new MachineSeven().HasRecoveryWorkFor(MachineSeven.XpProfileId)
        || XpSystemThemesMirror.HasRecoveryWork;

    private static ClassicTransition? ReadTransition() =>
        File.Exists(OperationPath) ? JsonFile.Read<ClassicTransition>(OperationPath) : null;

    private static void RecordTransition(ClassicTransition transition) => JsonFile.Write(OperationPath, transition);

    private sealed record ClassicTransition(string Target, string Phase, bool RestartMenu, bool RestartEngine);

    private string RecoveryTarget() => ReadTransition()?.Target ?? ActiveTarget
        ?? (new MachineSeven().HasRecoveryWorkFor(MachineSeven.XpProfileId)
            || XpSystemThemesMirror.HasRecoveryWork
            || themeFilesTransactions.History(false).Any(receipt => receipt.Status != "RolledBack") ? "windows-xp"
        : shellTransactions.History(false).FirstOrDefault(
            receipt => receipt.Status != "RolledBack" && receipt.ProfileId is "windows95" or "windowsxp")?.ProfileId
            == "windowsxp" ? "windows-xp" : "windows-95");

    public static void Guard()
    {
        DesktopController.EnsureLab();
    }
    public SetupCheck[] Check(string target)
    {
        var theme = ClassicThemes.Get(target);
        var results = new List<SetupCheck>();
        void Verify(string name, Action check)
        {
            try { check(); results.Add(new(name, true, UiText.Get("Classic95Setup.Ready"))); }
            catch (Exception error) { results.Add(new(name, false, error.Message)); }
        }

        Verify("Windows", () => { if (theme.Xp) XpCompatibility.Require(); else Guard(); });
        if (results[0].Ready)
        {
            Verify(UiText.Get("Classic95Setup.AppearanceRequirements"), () => Prepare(theme));
            if (!results[1].Ready && results[1].Detail == UiText.Get("Classic95Setup.RestoreThePreviousAppearanceBeforeApplyingWindows"))
                VerifyExternalDependencies();
        }
        else
        {
            VerifyExternalDependencies();
        }
        void VerifyExternalDependencies()
        {
            Verify("Open-Shell", RequireOpenShell);
            if (theme.Xp)
            {
                Verify(UiText.Get("Classic95Setup.LunaBluePack"), () =>
                {
                    _ = XpThemePack.ReadDefault(content);
                    if (!HasRecoveryWork && XpThemePack.NeedsOfficialPackUpdate(content))
                        throw new InvalidOperationException(UiText.Get("Classic95Setup.XpPackUpdateAvailable"));
                });
                Verify("SecureUxTheme", () => XpRuntime.Check(content));
            }
        }
        return results.ToArray();
    }

    private static void RequireOpenShell()
    {
        if (!ThemePreparation.OpenShellReady())
            throw new FileNotFoundException(UiText.Get("Classic95Setup.ClickPrepareThemeToInstallOpenShell"));
    }

    private (Plan Desktop, Plan Modules, XpThemePack? Xp) Prepare(ClassicTheme theme)
    {
        if (ReadTransition() is { Phase: not "Applied" })
            throw new InvalidOperationException(UiText.Get("Classic95Setup.ThePreviousOperationWasInterruptedRestoreThe"));
        if (theme.Xp && HasRecoveryWork && RecoveryTarget() != theme.Id)
            throw new InvalidOperationException(UiText.Get("Classic95Setup.RestoreThePreviousAppearanceBeforeApplyingWindows"));
        if (store is null || catalog is null)
            throw new InvalidOperationException(UiText.Get("Classic95Setup.TheWinMimCatalogIsRequiredToApply"));
        if (new DesktopController().HasRecoveryWork)
            throw new InvalidOperationException(UiText.Get("Classic95Setup.RestoreThePreviousAppearanceBeforeApplyingWindows"));
        if (ClassicSession.ActiveSession < 1 || Process.GetCurrentProcess().SessionId != ClassicSession.ActiveSession)
            throw new InvalidOperationException(UiText.Get("Classic95Setup.SignInToTheActiveLocalWindows"));
        if (!File.Exists(DesktopController.FindHelper()) || theme.Xp && ProfilePlanner.FindController() is null)
            throw new FileNotFoundException(UiText.Get("Classic95Setup.TheWinMimHelperIsMissingRepairThe"));
        RetroBarHost.EnsureNoForeignInstance(root);
        var errors=store.VerifyAll(catalog);if(errors.Length!=0)throw new InvalidDataException(string.Join("; ",errors));
        RequireOpenShell();
        var xp = theme.Xp ? XpThemePack.ReadDefault(content) : null;
        if (theme.Xp)
        {
            if (!HasRecoveryWork && XpThemePack.NeedsOfficialPackUpdate(content))
                throw new InvalidOperationException(UiText.Get("Classic95Setup.XpPackUpdateAvailable"));
            XpRuntime.Check(content);
            ClassicSession.RequireThemedXpSession();
        }
        var preview=Classic95Profile.Build(content,root,theme.Xp?XpAppearance.ReadPhysical():ClassicAppearance.Read(),target:theme.Id,xpPack:xp);
        string? iconPack = xp?.IconPackDirectory;
        var modulePlan=new ProfilePlanner(store,catalog).Build(theme.ShellProfile,autostart:true,hostExecutable:host.Executable,resumeLauncher:ProfilePlanner.FindController(),privateIconPack:iconPack);
        if(modulePlan.Blockers.Count!=0)throw new InvalidOperationException(string.Join("; ",modulePlan.Blockers));
        return (preview, modulePlan, xp);
    }

    public async Task<Receipt> ApplyAsync(IProgress<string>? progress=null,CancellationToken token=default)
        =>await ApplyThemeAsync("windows-95",progress,token);
    public async Task<Receipt> ApplyThemeAsync(string target,IProgress<string>? progress=null,CancellationToken token=default)
    {
        var theme = ClassicThemes.Get(target);
        if (theme.Xp) XpCompatibility.Require(); else Guard();
        using var operation = await ClassicOperationLock.AcquireAsync(Data, token);
        var (preview, modulePlan, xp) = Prepare(theme);
        var current=desktopTransactions.History(false).FirstOrDefault(r=>r.Status!="RolledBack");
        if(current is {Status:"Applied"} && ClassicThemes.FromReceipt(current.ProfileId)==target
            && IsUnchanged(desktopTransactions,new DesktopBackend(root,preserveStyleMetrics:true))
            && IsUnchanged(shellTransactions,new WindowsBackend(Path.Combine(Data,"Host")),theme.ShellProfile)
            && MatchesPlan(new DesktopBackend(root,preserveStyleMetrics:true),preview)
            && MatchesPlan(new WindowsBackend(Path.Combine(Data,"Host")),modulePlan)
            && (target=="windows-95"||IsUnchanged(panelTransactions,new RetroBarSettingsBackend(RetroBarHost.SettingsPath)))
            && (!theme.Xp || (IsUnchanged(retroBarThemesTransactions, new WindowsBackend(RetroBarHost.ThemesDirectory))
                && IsUnchanged(themeFilesTransactions, new WindowsBackend(XpThemesCatalog.UserThemesDirectory))
                && MachineSeven.IsConfigured(MachineSeven.XpProfileId))))
        {
            host.Start();if(target!="windows-95")await RetroBarHost.StartAsync(root);
            var existing=JsonFile.Read<Receipt>(current.FilePath);existing.FilePath=current.FilePath;return existing;
        }
        WinMimLog.Info("Classic95Setup", $"Applying target={target} (xp={theme.Xp}, hadRecoveryWork={HasRecoveryWork}).");
        if(HasRecoveryWork)await RestoreCoreAsync(progress);
        var plan=Classic95Profile.Build(content,root,theme.Xp?XpAppearance.ReadPhysical():ClassicAppearance.Read(),target:target,xpPack:xp);
        var transition = new ClassicTransition(target, "Applying", IsMenuRunning(), host.IsRunning());
        RecordTransition(transition);
        Receipt? desktopReceipt = null;
        try
        {
            progress?.Report(UiText.Get("Classic95Setup.StoppingThePreviousAppearance"));
            await StopMenuAsync();
            await WithDesktopStoppedAsync(theme.Xp, async()=>
            {
            await host.StopAsync();
            if (!theme.Xp)
            {
                progress?.Report(UiText.Get("Classic95Setup.EnablingNativeClassicRendering"));
                await switchSession(false);
            }
            token.ThrowIfCancellationRequested();progress?.Report(UiText.Get("Classic95Setup.PreparingClassicExplorerAndTheTaskbar"));
            shellTransactions.Apply(modulePlan,progress,token);
            // No Explorer may consume intermediate theme/cache state during
            // apply or an immediate transaction rollback. Start its host only
            // after all desktop settings have reached their committed state.
            desktopReceipt=desktopTransactions.Apply(plan,progress,token,allowProfileUpdate:true);
            if(xp!=null)
            {
                themeFilesTransactions.Apply(XpThemesCatalog.BuildPlan(xp,root,useSystemThemesMirror:true),progress,token,allowProfileUpdate:true);
                retroBarThemesTransactions.Apply(RetroBarHost.BuildXpThemesPlan(),progress,token,allowProfileUpdate:true);
            }
            if(target!="windows-95")panelTransactions.Apply(RetroBarSettingsBackend.Plan(theme,Path.Combine(root,"QuickLaunch"),xp?.RetroBarTheme),progress,token);
            if(theme.Xp)DesktopController.ClearExplorerIconCache();
            }, () =>
            {
                progress?.Report(UiText.Get("Classic95Setup.RestartingTheShellFor")+theme.Name);
                host.Start();
                return Task.CompletedTask;
            });
            if(theme.Xp)
            {
                await host.WaitForExplorerAsync(TimeSpan.FromSeconds(45),token);
                await new MachineSeven().EnsureConfiguredAsync(MachineSeven.XpProfileId, xpPackManifest: xp?.ManifestPath, cancellationToken: token);
            }
            StartMenu();if(target!="windows-95")await RetroBarHost.StartAsync(root);
            DesktopIconOverrides.Refresh();
            if (theme.Xp) XpDesktopResources.RefreshCursors();
            RecordTransition(transition with { Phase = "Applied" });
            WinMimLog.Info("Classic95Setup", $"Applied target={target} successfully.");
            return desktopReceipt!;
        }
        catch (Exception original)
        {
            WinMimLog.Error("Classic95Setup", $"Apply failed for target={target}; starting rollback.", original);
            try { await RestoreCoreAsync(progress); }
            catch (Exception recovery)
            {
                throw new AggregateException(UiText.Get("Classic95Setup.ApplyWasInterruptedYouCanResumeRestoration"), original, recovery);
            }
            throw;
        }
    }
    private static bool IsUnchanged(TransactionManager manager,IChangeBackend backend,string? profile=null)
    {
        var receipt=manager.History(false).FirstOrDefault(r=>r.Status!="RolledBack");
        if(receipt is not {Status:"Applied"}||profile!=null&&receipt.ProfileId!=profile)return false;
        var full=JsonFile.Read<Receipt>(receipt.FilePath);
        return full.Entries.All(entry=>backend.Read(entry.Change).Fingerprint==entry.ExpectedAfter);
    }
    private static bool MatchesPlan(IChangeBackend backend,Plan plan)=>plan.Changes.All(change=>
    {
        var current=backend.Read(change);var desired=ValueState.Desired(change);
        if(current.Fingerprint==desired.Fingerprint)return true;
        // Generated module INIs carry a notification timestamp. Ignore only
        // that field when checking a repeat; versions/settings/files still
        // must match the new plan, so upgrades cannot reuse stale receipts.
        if(change.Kind!=ChangeKind.File||!change.Target.StartsWith("Data/Engine/Mods/",StringComparison.Ordinal)||!change.Target.EndsWith(".ini",StringComparison.Ordinal)||current.Bytes==null||change.Content==null)return false;
        string[] Configuration(byte[] bytes)=>System.Text.Encoding.Unicode.GetString(bytes).Split('\n').Where(line=>!line.StartsWith("SettingsChangeTime=",StringComparison.Ordinal)).ToArray();
        return Configuration(current.Bytes).SequenceEqual(Configuration(change.Content));
    });
    private Task WithDesktopStoppedAsync(bool xp, Func<Task> action, Func<Task> afterTransition, bool recovering = false, bool allowElevated = false) =>
        xp ? host.WithXpDesktopStoppedAsync(action, afterTransition, recovering, allowElevated) : host.WithDesktopStoppedAsync(action, afterTransition, allowElevated);

    public async Task RestoreAsync(IProgress<string>? progress = null, bool allowElevated = false, bool forUninstall = false)
    {
        EnsureRecoveryAllowed(allowElevated);
        using var operation = await ClassicOperationLock.AcquireAsync(Data);
        EnsureRecoveryAllowed(allowElevated);
        await RestoreCoreAsync(progress, allowElevated, forUninstall);
    }

    private void EnsureRecoveryAllowed(bool allowElevated = false)
    {
        if (RecoveryTarget() == "windows-xp") XpCompatibility.Require(recovering: true, allowElevated: allowElevated); else DesktopController.EnsureLab(allowElevated);
    }
    private async Task RestoreCoreAsync(IProgress<string>? progress, bool allowElevated = false, bool forUninstall = false)
    {
        if (!HasRecoveryWork) return;
        // A transition can die before the first receipt, or after the last receipt
        // was rolled back but before the shell returned. Keep the marker in both cases.
        var transition = ReadTransition() ?? new ClassicTransition(RecoveryTarget(),
            "Restoring", RestartMenu: true, RestartEngine: true);
        bool xp = transition.Target == "windows-xp";
        RecordTransition(transition with { Phase = "Restoring" });

        var errors = new List<Exception>();
        async Task AttemptAsync(string stage, Func<Task> action)
        {
            try { await action(); }
            catch (Exception error) { errors.Add(new IOException(stage + ": " + error.Message, error)); }
        }
        Task UndoAsync(TransactionManager manager, Func<Receipt,bool>? owns = null, IReadOnlySet<string>? preserve = null,
            Func<JournalEntry, ValueState, bool>? acceptCurrentState = null)
        {
            manager.RollbackOwned(progress, owns, preserve, acceptCurrentState);
            return Task.CompletedTask;
        }

        // Stop owned UI independently. Even if it cannot stop, try to restore the
        // other domains. Do not touch module files while their engine may be live.
        WinMimLog.Info("Classic95Setup", $"Starting RestoreCoreAsync (target={transition.Target}, xp={xp}, allowElevated={allowElevated}, forUninstall={forUninstall}).");
        await AttemptAsync(UiText.Get("Classic95Setup.Taskbar"), () => RetroBarHost.StopAsync(root));
        await AttemptAsync(UiText.Get("Classic95Setup.StartMenu"), StopMenuAsync);
        // Perform elevated HKLM/mirror restoration before stopping Explorer so the user sees UAC normally.
        if (xp)
        {
            var machine = new MachineSeven();
            if (machine.HasRecoveryWorkFor(MachineSeven.XpProfileId) || XpSystemThemesMirror.HasRecoveryWork)
                await AttemptAsync(UiText.Get("SevenSetup.SystemSettings"), () => machine.RestoreElevatedAsync(MachineSeven.XpProfileId));
        }
        await AttemptAsync(UiText.Get("Classic95Setup.Shell"), () => WithDesktopStoppedAsync(xp, async () =>
        {
            var preserve = RetroBarSettingsBackend.Fields
                .Select(key => new Change { Kind = ChangeKind.File, Target = key }.Identity).ToHashSet();
            await AttemptAsync(UiText.Get("Classic95Setup.TaskbarSettings"), () => UndoAsync(panelTransactions, preserve: preserve, acceptCurrentState: IsManagedRetroBarThemeSwitch));
            await AttemptAsync(UiText.Get("Classic95Setup.TaskbarSettings"), () => UndoAsync(retroBarThemesTransactions));

            bool engineStopped = false;
            await AttemptAsync(UiText.Get("Classic95Setup.StoppingTheEngine"), async () =>
            {
                await host.StopAsync();
                engineStopped = true;
            });
            var xpPack = xp && content.Length != 0 ? XpThemePack.TryReadDefault(content) : null;
            Func<JournalEntry, ValueState, bool>? acceptXpThemeSwitch = !xp ? null : (entry, state) =>
                (entry.Change.Kind == ChangeKind.VisualStyle && (!state.Exists || (state.Value is not null
                    && XpThemesCatalog.IsManagedXpVisualStyle(VisualStyleState.Decode(state.Value).Path, xpPack, requireExists: false))))
                || XpThemesCatalog.IsThemeSwitchManagedChange(entry.Change);
            await AttemptAsync(UiText.Get("Classic95Setup.DesktopSettings"), () => UndoAsync(desktopTransactions,
                xp ? receipt => receipt.ProfileId == "desktop-windows-xp" : null, acceptCurrentState: acceptXpThemeSwitch));
            if (xp)
            {
                await AttemptAsync(UiText.Get("Classic95Setup.DesktopSettings"), () => UndoAsync(themeFilesTransactions,
                    acceptCurrentState: (_, _) => true));
                DesktopController.ClearExplorerIconCache();
            }
            if (engineStopped)
                await AttemptAsync(UiText.Get("Classic95Setup.Modules"), () => UndoAsync(shellTransactions,
                    receipt => receipt.ProfileId == "windowsxp" || !xp && receipt.ProfileId == "windows95"));

            if (!xp) await AttemptAsync(UiText.Get("Classic95Setup.AccessToVisualStyles"), () => switchSession(true));
            ClassicAppearance.NotifyThemeChanged();
            if (transition.Target == "windows-xp") XpDesktopResources.RefreshCursors();
        }, async () =>
        {
            if (!forUninstall && errors.Count == 0 && transition.RestartEngine && File.Exists(SafePath.Under(Path.Combine(Data, "Host"), "active-profile.json")))
            {
                await AttemptAsync(UiText.Get("Classic95Setup.StartingThePreviousEngine"), () =>
                {
                    if (catalog is null)
                        throw new FileNotFoundException(UiText.Get("Classic95Setup.TheWindowsShellWasRestoredTheWinMim"));
                    host.Start();
                    return Task.CompletedTask;
                });
            }
        }, recovering: true, allowElevated: allowElevated));
        if (!forUninstall && transition.RestartMenu && IsOpenShellAutoStartEnabled())
            await AttemptAsync(UiText.Get("Classic95Setup.StartingTheStartMenu"), () => { StartMenu(); return Task.CompletedTask; });
        try { new WindowsBackend(Path.Combine(Data, "Host")).CleanupRetiredModules(); } catch { }
        try { new WindowsBackend(root).CleanupRetiredModules(); } catch { }
        if (xp && errors.Count == 0)
        {
            if (File.Exists(SafePath.Under(Path.Combine(Data, "Host"), "active-profile.json")))
            {
                try { await host.WaitForExplorerAsync(TimeSpan.FromSeconds(15)); }
                catch (Exception ex) { WinMimLog.Warn("Classic95Setup", "Explorer wait before icon refresh timed out after XP Restore.", ex); }
            }
            bool shellReady = DesktopIconOverrides.WaitForDesktopShellViewReady(TimeSpan.FromSeconds(12));
            WinMimLog.Info("Classic95Setup", $"Desktop shell view readiness before XP Restore icon refresh: ready={shellReady}.");
        }
        DesktopIconOverrides.Refresh(waitForShellView: xp && errors.Count == 0);
        if (errors.Count != 0)
        {
            WinMimLog.Error("Classic95Setup", $"RestoreCoreAsync finished with {errors.Count} error(s) for target={transition.Target}.");
            throw new AggregateException(UiText.Get("Classic95Setup.RecoveryIsIncompleteRunItAgainTo"), errors);
        }
        File.Delete(OperationPath);
        WinMimLog.Info("Classic95Setup", $"RestoreCoreAsync completed cleanly for target={transition.Target}.");
    }

    private static bool IsOpenShellAutoStartEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\OpenShell\StartMenu\Settings");
            return key?.GetValue("AutoStart") is int val && val != 0;
        }
        catch { return false; }
    }
    public async Task<bool> ResumeAsync()
    {
        using var operation = await ClassicOperationLock.AcquireAsync(Data);
        if (!HasRecoveryWork) return false;
        bool xp = RecoveryTarget() == "windows-xp";
        if (xp) XpCompatibility.Require(recovering: true); else Guard();
        var active = desktopTransactions.History(false).FirstOrDefault(receipt => receipt.Status != "RolledBack");
        if (ReadTransition() is { Phase: not "Applied" } || (active?.Status != "Applied" && HasRecoveryWork))
        {
            await RestoreCoreAsync(null);
            return false;
        }
        if (!IsActive) return false;
        var receipt=desktopTransactions.History().First(r=>r.Status=="Applied");
        var saved=receipt.Entries.Single(e=>e.Change.Kind==ChangeKind.File&&e.Change.Target=="classic-appearance.json");
        var backend=new WindowsBackend(root);if(backend.Read(saved.Change).Fingerprint!=saved.ExpectedAfter)throw new IOException(UiText.Get("Classic95Setup.TheSavedClassicPaletteWasChanged"));
        var appearance=ClassicAppearance.Parse(File.ReadAllText(SafePath.Under(root,"classic-appearance.json")));
        if(ActiveTarget=="windows-xp")
        {
            XpCompatibility.Require();
            XpRuntime.Check(content);
            var xpPack = XpThemePack.ReadDefault(content);
            ClassicSession.RequireThemedXpSession();
            if(!IsUnchanged(shellTransactions,new WindowsBackend(Path.Combine(Data,"Host")),"windowsxp"))throw new IOException(UiText.Get("Classic95Setup.XPModulesChangedAfterApplyTheChanges"));
            var backendDesktop=new DesktopBackend(root,preserveStyleMetrics:true);
            foreach(var entry in receipt.Entries.Where(e=>e.Change.Kind is ChangeKind.File or ChangeKind.VisualStyle))
            {
                var currentState = backendDesktop.Read(entry.Change);
                if (currentState.Fingerprint == entry.ExpectedAfter) continue;
                // Allow users to switch between Windows XP styles (Blue / Olive Green / Silver)
                // directly inside Windows Control Panel without blocking logon resume.
                if (entry.Change.Kind == ChangeKind.VisualStyle && currentState.Value is not null)
                {
                    var activeStyle = VisualStyleState.Decode(currentState.Value);
                    if (XpThemesCatalog.IsStyleFromPack(xpPack, activeStyle.Path)) continue;
                }
                throw new IOException(UiText.Get("Classic95Setup.XPResourceOrStyleChangedAfterApply")+entry.Change.Target);
            }
        }
        else
        {
            string dacl=new ClassicSession(ClassicSession.ActiveSession).Inspect().Value!;
            if(!dacl.Contains("(D;;LC;;;IU)",StringComparison.Ordinal))await switchSession(false);
            ClassicAppearance.Write(appearance);
        }
        if(ActiveTarget is string target && target!="windows-95")
        {
            if (target == "windows-xp")
                try { await SyncActiveXpThemeCoreAsync(restartLiveShell: false); } catch { }
            await RetroBarHost.StartAsync(root);
        }
        return true;
    }

    public static async Task<bool> SyncActiveXpThemeAsync(string content)
    {
        if (ActiveTarget != "windows-xp") return false;
        using var operation = await ClassicOperationLock.AcquireAsync(Data);
        if (ActiveTarget != "windows-xp") return false;
        return await new Classic95Setup(content).SyncActiveXpThemeCoreAsync(restartLiveShell: true);
    }

    internal static bool IsManagedRetroBarThemeSwitch(JournalEntry entry, ValueState currentState)
    {
        if (entry.Change.Kind != ChangeKind.File
            || !entry.Change.Target.Equals("Theme", StringComparison.OrdinalIgnoreCase)
            || !currentState.Exists
            || currentState.Bytes is null)
            return false;
        try
        {
            string? themeName = System.Text.Json.JsonSerializer.Deserialize<string>(currentState.Bytes);
            return RetroBarHost.IsManagedXpTheme(themeName);
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    internal static void RollbackRetroBarPanelAndThemes(TransactionManager panelTx, TransactionManager themesTx, IProgress<string>? progress = null)
    {
        var preserve = RetroBarSettingsBackend.Fields
            .Select(key => new Change { Kind = ChangeKind.File, Target = key }.Identity).ToHashSet();
        panelTx.RollbackOwned(progress, preserveUserChanges: preserve, acceptCurrentState: IsManagedRetroBarThemeSwitch);
        themesTx.RollbackOwned(progress);
    }

    internal static async Task<bool> SyncRetroBarXpThemeAsync(TransactionManager themesTx, RetroBarSettingsBackend retroBackend, string themesDir,
        string desiredRetroBar, Func<Task>? beforeWriteAsync = null)
    {
        bool stopped = false;
        async Task EnsureBeforeWriteAsync()
        {
            if (stopped || beforeWriteAsync is null) return;
            await beforeWriteAsync();
            stopped = true;
        }
        bool themesRefreshed = false;
        if (desiredRetroBar.StartsWith("WinMim XP ", StringComparison.OrdinalIgnoreCase)
            && !RetroBarHost.AreCustomXpThemesCurrent(themesDir))
        {
            await EnsureBeforeWriteAsync();
            try
            {
                themesTx.Apply(RetroBarHost.BuildXpThemesPlan(), allowProfileUpdate: true,
                    acceptCurrentState: (entry, state) => RetroBarHost.IsExactManagedXpThemeXaml(state.Bytes, entry));
                themesRefreshed = RetroBarHost.AreCustomXpThemesCurrent(themesDir);
            }
            catch (Exception error)
            {
                WinMimLog.Warn("Classic95Setup", "Could not stage/update custom RetroBar XP themes during sync; falling back if needed.", error);
            }
        }
        string effectiveTheme = RetroBarHost.ResolveXpThemeForSettings(desiredRetroBar, themesDir);
        var themeKey = new Change { Kind = ChangeKind.File, Target = "Theme" };
        var desiredRetroState = new ValueState { Exists = true, Kind = "File", Bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(effectiveTheme) };
        bool themeChanged = retroBackend.Read(themeKey).Fingerprint != desiredRetroState.Fingerprint;
        if (themeChanged)
        {
            await EnsureBeforeWriteAsync();
            retroBackend.Write(themeKey, desiredRetroState);
        }
        return themesRefreshed || themeChanged;
    }

    private async Task<bool> SyncActiveXpThemeCoreAsync(bool restartLiveShell)
    {
        var xpPack = XpThemePack.TryReadDefault(content);
        if (xpPack is null) return false;
        var desktop = new DesktopBackend(root, preserveStyleMetrics: true);
        var styleState = desktop.Read(new Change { Kind = ChangeKind.VisualStyle, Target = "Windows.VisualStyle" });
        if (!styleState.Exists || string.IsNullOrEmpty(styleState.Value)) return false;
        var activeStyle = VisualStyleState.Decode(styleState.Value);
        if (!XpThemesCatalog.IsStyleFromPack(xpPack, activeStyle.Path)) return false;

        bool changed = false;
        string desiredRetroBar = XpThemesCatalog.DetectRetroBarTheme(activeStyle.Path, activeStyle.Color);
        var retroBackend = new RetroBarSettingsBackend(RetroBarHost.SettingsPath);
        bool stoppedRetroBar = false;
        try
        {
            if (await SyncRetroBarXpThemeAsync(retroBarThemesTransactions, retroBackend, RetroBarHost.ThemesDirectory, desiredRetroBar,
                beforeWriteAsync: async () =>
                {
                    if (restartLiveShell)
                    {
                        await RetroBarHost.StopAsync(root);
                        stoppedRetroBar = true;
                    }
                }))
            {
                changed = true;
            }
        }
        finally
        {
            if (stoppedRetroBar)
                await RetroBarHost.StartAsync(root);
        }

        string desiredVariation = XpThemesCatalog.DetectOpenShellVariation(activeStyle.Path, activeStyle.Color);
        var skinVar = new Change
        {
            Kind = ChangeKind.Registry,
            Target = DesktopRegistryPolicy.Shell,
            ValueName = "SkinVariationC2",
            ValueKind = "String",
            Value = desiredVariation
        };
        var desiredVarState = ValueState.Desired(skinVar);
        if (desktop.Read(skinVar).Fingerprint != desiredVarState.Fingerprint)
        {
            desktop.Write(skinVar, desiredVarState);
            changed = true;
            if (restartLiveShell && IsMenuRunning())
            {
                await StopMenuAsync();
                StartMenu();
            }
        }
        return changed;
    }
    private static string ShellPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Open-Shell","StartMenu.exe");
    private static bool IsMenuRunning()
    {
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcessesByName("StartMenu"))
        {
            using (process)
                try
                {
                    if (process.SessionId == session && string.Equals(WindowsProcessInfo.ImagePath(process.Id), ShellPath, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
        }
        return false;
    }

    private static async Task StopMenuAsync()
    {
        if (!File.Exists(ShellPath)) return;
        using var process=Process.Start(new ProcessStartInfo(ShellPath,"-exit"){UseShellExecute=false,CreateNoWindow=true});
        if(process!=null)await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
    }
    private static void StartMenu()
    {
        if (File.Exists(ShellPath)) Process.Start(new ProcessStartInfo(ShellPath) { UseShellExecute = true })?.Dispose();
    }
}
