using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AeroForge.Core;

namespace AeroForge.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        UiText.LoadLanguage();
        bool preferMachineLog = OperatingSystem.IsWindows() && WindowsBackend.Inspect().IsAdministrator;
        WinMimLog.Configure("winmim", preferMachineDir: preferMachineLog);
        WinMimLog.LogSessionStart("app", e.Args);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                WinMimLog.Error("AppDomain", $"Unhandled exception (terminating={args.IsTerminating})", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WinMimLog.Error("TaskScheduler", "Unobserved task exception", args.Exception);
        };
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
        DispatcherUnhandledException += (_, error) =>
        {
            WinMimLog.Error("Dispatcher", error.Exception.Message, error.Exception);
            MessageBox.Show(error.Exception.Message, "WinMim", MessageBoxButton.OK, MessageBoxImage.Error);
            error.Handled = true;
        };
        try
        {
            if (e.Args.FirstOrDefault() == "--set-autostart")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    bool enable = e.Args.Length > 1 && e.Args[1] is "1" or "true" or "on";
                    AppAutostart.SetEnabled(enable);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    WinMimLog.Error("Autostart", "Failed to apply --set-autostart.", ex);
                    Shutdown(1);
                }
                return;
            }
            if (e.Args.FirstOrDefault() == "--uninstall-restore")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                WinMimLog.DualInfo("UninstallRestore", "Starting --uninstall-restore.");
                int uiLevel = 0;
                int uiIdx = Array.IndexOf(e.Args, "--ui-level");
                if (uiIdx >= 0 && uiIdx + 1 < e.Args.Length)
                    int.TryParse(e.Args[uiIdx + 1], out uiLevel);
                bool hasExplicitFlags = e.Args.Any(a => a is "--remove-openshell" or "--remove-secureuxtheme" or "--remove-openglass" or "--remove-files" or "--remove-data");
                var cleanupSelection = new CleanupSelection(
                    RemoveOpenShell: e.Args.Contains("--remove-openshell"),
                    RemoveSecureUxTheme: e.Args.Contains("--remove-secureuxtheme"),
                    RemoveOpenGlass: e.Args.Contains("--remove-openglass"),
                    RemoveDownloadedFiles: e.Args.Contains("--remove-files"),
                    RemoveAppData: e.Args.Contains("--remove-data"));
                CleanupInventory? inventory = null;
                try { AppAutostart.SetEnabled(false); } catch { }
                if (!hasExplicitFlags && uiLevel >= 4)
                {
                    try
                    {
                        inventory = ComponentCleanup.Inspect();
                        bool anyOptional = inventory.OpenShell is not null || inventory.SecureUxTheme is not null
                            || inventory.OpenGlass is not null || inventory.HasDownloadedFiles || inventory.HasAppData;
                        if (anyOptional)
                        {
                            using var optionsForm = new UninstallOptionsForm(UninstallOptionsMode.Uninstall, inventory, hasActiveAppearance: false);
                            if (optionsForm.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                                cleanupSelection = optionsForm.Selection;
                        }
                    }
                    catch (Exception ex)
                    {
                        WinMimLog.DualError("UninstallRestore", "Could not show optional cleanup dialog.", ex);
                    }
                }
                string errFile = Path.Combine(Classic95Setup.Data, "uninstall-restore-error.txt");
                var errors = new List<string>();
                try
                {
                    string content = Path.Combine(AppContext.BaseDirectory, "content");
                    await Task.Run(async () =>
                    {
                        try
                        {
                            if (Classic95Setup.HasRecoveryWork)
                            {
                                WinMimLog.DualInfo("UninstallRestore", "Restoring Classic/XP appearance.");
                                await Classic95Setup.ForRecovery(content).RestoreAsync(allowElevated: true, forUninstall: true);
                            }
                        }
                        catch (Exception ex) { WinMimLog.DualError("UninstallRestore", "Classic/XP restore failed.", ex); errors.Add("Classic/XP: " + ex); }
                        try
                        {
                            if (Directory.Exists(content))
                            {
                                var seven = new SevenSetup(content);
                                if (seven.HasRecoveryWork)
                                {
                                    WinMimLog.DualInfo("UninstallRestore", "Restoring Windows 7 appearance.");
                                    await seven.RestoreAsync(allowElevated: true);
                                }
                            }
                        }
                        catch (Exception ex) { WinMimLog.DualError("UninstallRestore", "Seven restore failed.", ex); errors.Add("Seven: " + ex); }
                        try
                        {
                            if (XpSystemThemesMirror.HasRecoveryWork)
                            {
                                WinMimLog.DualInfo("UninstallRestore", "Restoring XP system themes mirror.");
                                XpSystemThemesMirror.Restore();
                            }
                        }
                        catch (Exception ex) { WinMimLog.DualError("UninstallRestore", "Mirror restore failed.", ex); errors.Add("Mirror: " + ex); }
                        try
                        {
                            var machine = new MachineSeven();
                            if (machine.HasRecoveryWork)
                            {
                                WinMimLog.DualInfo("UninstallRestore", "Restoring MachineSeven HKLM settings.");
                                await machine.RestoreElevatedAsync();
                            }
                        }
                        catch (Exception ex) { WinMimLog.DualError("UninstallRestore", "Machine restore failed.", ex); errors.Add("Machine: " + ex); }
                    });
                    try { AppUpdater.CleanupOldArtifacts(); } catch { }
                    try { new WindowsBackend(Path.Combine(Classic95Setup.Data, "Host")).CleanupRetiredModules(); } catch { }
                    try { new WindowsBackend(Path.Combine(Classic95Setup.Data, "Classic95")).CleanupRetiredModules(); } catch { }
                    try { new WindowsBackend(new DesktopController().Root).CleanupRetiredModules(); } catch { }
                    if (cleanupSelection.AnySelected)
                    {
                        try
                        {
                            inventory ??= ComponentCleanup.Inspect();
                            ComponentCleanup.SchedulePostMsiCleanup(cleanupSelection, inventory, interactive: uiLevel >= 4);
                        }
                        catch (Exception ex)
                        {
                            WinMimLog.DualError("UninstallRestore", "Failed to schedule post-MSI cleanup.", ex);
                        }
                    }
                    if (errors.Count == 0)
                    {
                        if (File.Exists(errFile)) File.Delete(errFile);
                        WinMimLog.DualInfo("UninstallRestore", "Completed cleanly (exit 0).");
                        Shutdown(0);
                    }
                    else
                    {
                        try { Directory.CreateDirectory(Classic95Setup.Data); File.WriteAllText(errFile, string.Join(Environment.NewLine + Environment.NewLine, errors)); } catch { }
                        WinMimLog.DualError("UninstallRestore", $"Completed with {errors.Count} error(s) (exit 1).");
                        Shutdown(1);
                    }
                }
                catch (Exception error)
                {
                    WinMimLog.DualError("UninstallRestore", "Fatal error in --uninstall-restore.", error);
                    try { Directory.CreateDirectory(Classic95Setup.Data); File.WriteAllText(errFile, error.ToString()); } catch { }
                    Shutdown(1);
                }
                return;
            }
            if (e.Args.FirstOrDefault() is "--restore-classic" or "--restore-theme")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    string content = Path.Combine(AppContext.BaseDirectory, "content");
                    bool elevated = WindowsBackend.Inspect().IsAdministrator;
                    await Task.Run(async () =>
                    {
                        bool classicRecovery = e.Args[0] == "--restore-classic" || Classic95Setup.HasRecoveryWork;
                        if (classicRecovery)
                            await Classic95Setup.ForRecovery(content).RestoreAsync(allowElevated: elevated);
                        if (e.Args[0] == "--restore-theme" && Directory.Exists(content) && new SevenSetup(content).HasRecoveryWork)
                            await new SevenSetup(content).RestoreAsync(allowElevated: elevated);
                        if (e.Args[0] == "--restore-theme" && XpSystemThemesMirror.HasRecoveryWork)
                            await new MachineSeven().RestoreElevatedAsync(MachineSeven.XpProfileId);
                        if (e.Args[0] == "--restore-theme" && new MachineSeven().HasRecoveryWork)
                            await new MachineSeven().RestoreElevatedAsync();
                    });
                    MessageBox.Show(UiText.Get("App.xaml.RecoveryCompleted"),
                        UiText.Get("App.xaml.WinMimRecovery"), MessageBoxButton.OK, MessageBoxImage.Information);
                    Shutdown();
                }
                catch (Exception error)
                {
                    MessageBox.Show(error is AggregateException failures
                        ? string.Join(Environment.NewLine, failures.Flatten().InnerExceptions.Select(failure => failure.Message))
                        : error.Message, UiText.Get("App.xaml.WinMimRecovery"), MessageBoxButton.OK, MessageBoxImage.Error);
                    Shutdown(1);
                }
                return;
            }
            if(e.Args.FirstOrDefault()=="--sync-xp-theme")
            {
                ShutdownMode=ShutdownMode.OnExplicitShutdown;
                string errFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AeroForge","xp-sync-error.txt");
                try
                {
                    string content = AeroForge.App.MainWindow.FindContent();
                    await Classic95Setup.SyncActiveXpThemeAsync(content);
                    if(File.Exists(errFile))File.Delete(errFile);
                }
                catch(Exception error)
                {
                    WinMimLog.Warn("XpSync", "Failed to sync active XP theme.", error);
                    try{Directory.CreateDirectory(Path.GetDirectoryName(errFile)!);File.WriteAllText(errFile,error.ToString());}catch{}
                }
                Shutdown();return;
            }
            if(e.Args.FirstOrDefault()=="--resume-shell")
            {
                ShutdownMode=ShutdownMode.OnExplicitShutdown;
                string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AeroForge");
                try
                {
                    var startedAt = DateTimeOffset.UtcNow;
                    bool classicRecovery = Classic95Setup.HasRecoveryWork;
                    if (!classicRecovery) DesktopController.EnsureLab();
                    string content = AeroForge.App.MainWindow.FindContent();
                    bool resumeClassic = classicRecovery && await new Classic95Setup(content).ResumeAsync();
                    bool sevenActive = !classicRecovery && new DesktopController().HasRecoveryWork;
                    WinMimLog.Info("ResumeShell", $"classicRecovery={classicRecovery}, resumeClassic={resumeClassic}, sevenActive={sevenActive}");
                    if (sevenActive) DesktopController.EnsureOpenShellStarted();
                    var catalog=new ContentStore(content).Load();
                    var runtime=new ShellHost(Path.Combine(root,"Host"),catalog);
                    bool shouldStartEngine = (resumeClassic || sevenActive) && File.Exists(Path.Combine(root, "Host", "active-profile.json"));
                    if (shouldStartEngine)
                    {
                        runtime.Start();
                        if (sevenActive)
                        {
                            await DesktopController.EnsureExplorerStartedAsync();
                            try { await runtime.WaitForExplorerAsync(TimeSpan.FromSeconds(20)); }
                            catch (Exception waitEx) { WinMimLog.Warn("ResumeShell", "WaitForExplorerAsync did not finish within 20s.", waitEx); }
                        }
                    }
                    if (sevenActive)
                    {
                        DesktopController.EnsureOpenShellStarted();
                        DesktopBackend.NotifySettingsChanged();
                    }
                    File.Delete(Path.Combine(root,"resume-error.txt"));
                    JsonFile.Write(Path.Combine(root,"resume-status.json"),new{requestedAt=startedAt,finishedAt=DateTimeOffset.UtcNow,state=shouldStartEngine?"StartRequested":"Idle",executable=runtime.Executable});
                    WinMimLog.Info("ResumeShell", $"Finished in {(DateTimeOffset.UtcNow - startedAt).TotalMilliseconds:F0} ms (engineStarted={shouldStartEngine}).");
                }
                catch(Exception error)
                {
                    WinMimLog.Error("ResumeShell", "Failed during --resume-shell.", error);
                    Directory.CreateDirectory(root);
                    File.WriteAllText(Path.Combine(root,"resume-error.txt"),error.ToString());
                    Shutdown(1);
                    return;
                }
                Shutdown();return;
            }
            if (e.Args.FirstOrDefault() == "--retro-files")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                string? folder = e.Args.Length > 1 ? Path.GetFullPath(e.Args[1]) : null;
                using var browser = new RetroFileBrowser(folder);
                System.Windows.Forms.Application.Run(browser);
                Shutdown();
                return;
            }
            if(e.Args.FirstOrDefault()=="--taskbar-properties")
            {ShutdownMode=ShutdownMode.OnExplicitShutdown;using var properties=new NativeTaskbarProperties();System.Windows.Forms.Application.Run(properties);Shutdown();return;}
            if(e.Args.FirstOrDefault() is "--xp-shutdown" or "--xp-logoff")
            {
                ShutdownMode=ShutdownMode.OnExplicitShutdown;
                XpPowerDialog.ShowModal(e.Args[0]=="--xp-shutdown"?XpPowerDialogMode.Shutdown:XpPowerDialogMode.LogOff);
                Shutdown();return;
            }
            if (e.Args.FirstOrDefault() == "--display-properties")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                int tab = e.Args.Length > 1 && int.TryParse(e.Args[1], out int parsed) ? parsed : 4;
                using var display = new XpDisplayPropertiesForm(tab);
                System.Windows.Forms.Application.Run(display);
                Shutdown(); return;
            }
            if (e.Args.FirstOrDefault() == "--control-panel")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("control.exe") { UseShellExecute = true })?.Dispose(); } catch { }
                Shutdown(); return;
            }
            if (e.Args.Length >= 3 && e.Args[0] == "--render-xp-dialog")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                if (e.Args[1] == "display") XpDisplayPropertiesForm.RenderPreview(4, e.Args[2]);
                else if (e.Args[1] == "themes") XpDisplayPropertiesForm.RenderPreview(0, e.Args[2]);
                else XpPowerDialog.RenderPreview(e.Args[1] == "logoff" ? XpPowerDialogMode.LogOff : XpPowerDialogMode.Shutdown, e.Args[2]);
                Shutdown(); return;
            }
            if (e.Args.Length == 3 && e.Args[0] == "--render-tool")
            {
                Window tool = e.Args[1] == "--switcher" ? new WindowSwitcher() : new ExtrasWindow(e.Args[1]);
                var content = (FrameworkElement)tool.Content;
                if (content is System.Windows.Controls.Panel panel) panel.Background = tool.Background;
                content.Measure(new Size(tool.Width, tool.Height)); content.Arrange(new Rect(0, 0, tool.Width, tool.Height)); content.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)tool.Width, (int)tool.Height, 96, 96, PixelFormats.Pbgra32);
                var background = new DrawingVisual();
                using (var context = background.RenderOpen()) context.DrawRectangle(tool.Background, null, new Rect(0, 0, tool.Width, tool.Height));
                bitmap.Render(background); bitmap.Render(content);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var target = File.Create(e.Args[2]); encoder.Save(target); Shutdown(); return;
            }
            if (e.Args.FirstOrDefault() == "--switcher") { new WindowSwitcher().Show(); return; }
            if (e.Args.FirstOrDefault() is "--gadgets" or "--media" or "--mines")
            {
                string? native=PrivateExtras.NativeApplication(e.Args[0][2..]);
                if(native!=null){
                    var start=new System.Diagnostics.ProcessStartInfo(native){UseShellExecute=true};
                    if(e.Args[0]=="--gadgets")start.ArgumentList.Add("/showGadgets");
                    System.Diagnostics.Process.Start(start);Shutdown();return;
                }
                new ExtrasWindow(e.Args[0]).Show(); return;
            }
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            try { WinMimLog.MirrorRecentInstallerLogs(); } catch { }
            try { AppUpdater.CleanupOldArtifacts(); } catch { }
            try { new WindowsBackend(Path.Combine(Classic95Setup.Data, "Host")).CleanupRetiredModules(); } catch { }
            try { new WindowsBackend(Path.Combine(Classic95Setup.Data, "Classic95")).CleanupRetiredModules(); } catch { }
            try { new WindowsBackend(new DesktopController().Root).CleanupRetiredModules(); } catch { }
            using var window=new NativeMainForm();
            bool render=e.Args.FirstOrDefault() is "--render" or "--render-wizard" or "--render-native";
            if(render && e.Args.Length>=2)
            {
                window.Render(e.Args[1],e.Args.Length>=3?int.Parse(e.Args[2]):0);Shutdown();return;
            }
            if(e.Args.FirstOrDefault()=="--native-ui-smoke" && e.Args.Length==2)
            {window.Smoke(e.Args[1]);Shutdown();return;}
            if (!AppSettings.IsDisclaimerAccepted())
            {
                using var disclaimer = new FirstRunDisclaimerForm(requireAcceptance: true);
                if (disclaimer.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                {
                    WinMimLog.Info("Disclaimer", "User declined first-run disclaimer; exiting.");
                    Shutdown(0);
                    return;
                }
                AppSettings.MarkDisclaimerAccepted();
                WinMimLog.Info("Disclaimer", "User accepted first-run disclaimer.");
            }
            if(e.Args.FirstOrDefault()=="--advanced")window.SelectPage(1);
            System.Windows.Forms.Application.Run(window);
            Shutdown();
        }
        catch (Exception ex) { MessageBox.Show(ex.ToString(), "WinMim startup failed", MessageBoxButton.OK, MessageBoxImage.Error); Shutdown(1); }
    }
}

