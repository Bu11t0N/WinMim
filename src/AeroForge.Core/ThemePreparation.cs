using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;

namespace AeroForge.Core;

[SupportedOSPlatform("windows")]
public sealed class ThemePreparation(string content)
{
    private const string OpenShellMsi = "OpenShellSetup64_4_4_198.msi";
    private const string OpenShellMsiHash = "e3f7f41fe718d01a80f2af7f8d6f6c50aded56e1ea80f85d83eab03ac0cdd493";
    private static readonly string State = Path.Combine(Classic95Setup.Data, "Preparation");
    private static readonly string Cache = Path.Combine(State, "Downloads");
    private static readonly string SystemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
    private const string OpenShellSettings = @"Software\OpenShell\StartMenu\Settings";
    internal static string OpenShellExecutable => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Open-Shell", "StartMenu.exe");
    internal static string OpenShellClassicExplorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Open-Shell", "ClassicExplorer64.dll");
    internal static string OpenGlassExecutable => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenGlass", "OpenGlassHost.exe");

    public static string[] Components(AppearanceTarget theme) => theme.Mode switch
    {
        AppearanceMode.Seven => ["Open-Shell 4.4.198", "SecureUxTheme 4.0.0", "OpenGlass 3.0.2.3749", UiText.Get("ThemePreparation.SevenResourcePackAuto")],
        AppearanceMode.Classic when theme.Id == "windows-xp" => ["Open-Shell 4.4.198", "SecureUxTheme 4.0.0", UiText.Get("ThemePreparation.XpResourcePackAuto")],
        AppearanceMode.Classic when theme.Id == "windows-95" => ["Open-Shell 4.4.198"],
        AppearanceMode.Classic => ["Open-Shell 4.4.198", UiText.Get("ThemePreparation.RetroBarIncludedWithWinMim")],
        _ => []
    };

    public static string DisabledReason(string target = "windows-95")
    {
        try
        {
            if (target == "windows-xp") XpCompatibility.Require(); else DesktopController.EnsureLab();
            if (RuntimeInformation.OSArchitecture != Architecture.X64 || !Environment.Is64BitProcess ||
                ClassicSession.ActiveSession != Process.GetCurrentProcess().SessionId)
                return UiText.Get("ThemePreparation.AStandardLocalWindowsX64SessionIs");
            return "";
        }
        catch (InvalidOperationException error) { return error.Message; }
    }

    public async Task PrepareAsync(string target, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var theme = AppearanceCatalog.Select(target).Target;
        if (!theme.Available) throw new InvalidOperationException(UiText.Get("ThemePreparation.PreparationIsCurrentlyUnavailableForThisTheme"));
        string disabled = DisabledReason(target);
        if (disabled.Length != 0) throw new InvalidOperationException(disabled);
        using var operation = await ClassicOperationLock.AcquireAsync(Classic95Setup.Data, cancellationToken);
        if (Classic95Setup.HasRecoveryWork || new DesktopController().HasRecoveryWork)
            throw new InvalidOperationException(UiText.Get("ThemePreparation.RestoreThePreviousAppearanceBeforeInstallingDependencies"));

        await PrepareDependencyAsync("open-shell", OpenShellReady, progress, cancellationToken);
        if (theme.Id == "windows-xp")
            await PrepareXpPackAsync(content, Cache, progress, cancellationToken);
        if (theme.Mode == AppearanceMode.Seven)
            await PrepareSevenPackAsync(content, Cache, progress, cancellationToken);
        if (theme.Mode == AppearanceMode.Seven || theme.Id == "windows-xp")
            await PrepareDependencyAsync("secureuxtheme", () => SecureUxReady(content), progress, cancellationToken);
        if (theme.Mode == AppearanceMode.Seven)
            await PrepareOpenGlassAsync(progress, cancellationToken);
    }

    internal static async Task<bool> PrepareSevenPackAsync(string contentRoot, string cacheDirectory,
        IProgress<string>? progress = null, CancellationToken token = default,
        HttpMessageHandler? transport = null, string? destinationRoot = null, string? selectionPath = null)
    {
        bool upToDate = destinationRoot is null
            ? SevenThemePack.TryReadDefault(contentRoot) is not null && !SevenThemePack.NeedsOfficialPackUpdate(contentRoot)
            : selectionPath is not null && File.Exists(selectionPath) && !SevenThemePack.NeedsOfficialPackUpdate(contentRoot, selectionPath, destinationRoot);
        if (upToDate)
        {
            progress?.Report(UiText.Get("ThemePreparation.SevenPackAlreadyReady"));
            return false;
        }
        string sourcePath = SafePath.Under(contentRoot, "seven/pack-source.json");
        if (!File.Exists(sourcePath)) return false;
        var descriptor = JsonFile.Read<Dependency>(sourcePath);
        if (string.IsNullOrWhiteSpace(descriptor.DownloadUrl) || string.IsNullOrWhiteSpace(descriptor.Sha256))
            return false;
        progress?.Report(UiText.Format("ThemePreparation.Downloading0", descriptor.Name));
        string archive;
        try
        {
            archive = await new PackageCache(cacheDirectory, transport).DownloadAsync(descriptor, progress, token);
        }
        catch (HttpRequestException error)
        {
            throw new IOException(UiText.Format("ThemePreparation.0TheOfficialSourceIsUnavailableRetry", descriptor.Name), error);
        }
        catch (TaskCanceledException error) when (!token.IsCancellationRequested)
        {
            throw new IOException(UiText.Format("ThemePreparation.0TheDownloadTimedOutYouCan", descriptor.Name), error);
        }
        token.ThrowIfCancellationRequested();
        progress?.Report(UiText.Get("ThemePreparation.ImportingSevenPack"));
        _ = SevenThemePack.ImportZip(archive, destinationRoot: destinationRoot, selectionPath: selectionPath);
        SevenThemePack.RecordOfficialPackSourceHash(descriptor.Sha256, selectionPath);
        progress?.Report(UiText.Get("ThemePreparation.SevenPackReady"));
        return true;
    }

    internal static async Task<bool> PrepareXpPackAsync(string contentRoot, string cacheDirectory,
        IProgress<string>? progress = null, CancellationToken token = default,
        HttpMessageHandler? transport = null, string? destinationRoot = null, string? selectionPath = null)
    {
        bool upToDate = destinationRoot is null
            ? XpThemePack.TryReadDefault(contentRoot) is not null && !XpThemePack.NeedsOfficialPackUpdate(contentRoot)
            : selectionPath is not null && File.Exists(selectionPath) && !XpThemePack.NeedsOfficialPackUpdate(contentRoot, selectionPath, destinationRoot);
        if (upToDate)
        {
            progress?.Report(UiText.Get("ThemePreparation.XpPackAlreadyReady"));
            return false;
        }
        string sourcePath = SafePath.Under(contentRoot, "xp/pack-source.json");
        if (!File.Exists(sourcePath)) return false;
        var descriptor = JsonFile.Read<Dependency>(sourcePath);
        if (string.IsNullOrWhiteSpace(descriptor.DownloadUrl) || string.IsNullOrWhiteSpace(descriptor.Sha256))
            return false;
        progress?.Report(UiText.Format("ThemePreparation.Downloading0", descriptor.Name));
        string archive;
        try
        {
            archive = await new PackageCache(cacheDirectory, transport).DownloadAsync(descriptor, progress, token);
        }
        catch (HttpRequestException error)
        {
            throw new IOException(UiText.Format("ThemePreparation.0TheOfficialSourceIsUnavailableRetry", descriptor.Name), error);
        }
        catch (TaskCanceledException error) when (!token.IsCancellationRequested)
        {
            throw new IOException(UiText.Format("ThemePreparation.0TheDownloadTimedOutYouCan", descriptor.Name), error);
        }
        token.ThrowIfCancellationRequested();
        progress?.Report(UiText.Get("ThemePreparation.ImportingXpPack"));
        _ = XpThemePack.ImportZip(archive, destinationRoot: destinationRoot, selectionPath: selectionPath);
        XpThemePack.RecordOfficialPackSourceHash(descriptor.Sha256, selectionPath);
        progress?.Report(UiText.Get("ThemePreparation.XpPackReady"));
        return true;
    }

    internal static bool IsCompatibleOpenShellMissingExplorer()
    {
        if (!File.Exists(OpenShellExecutable)) return false;
        var version = FileVersionInfo.GetVersionInfo(OpenShellExecutable);
        return (version.FileMajorPart, version.FileMinorPart, version.FileBuildPart) == (4, 4, 198)
            && !File.Exists(OpenShellClassicExplorer);
    }

    public static bool OpenShellReady()
    {
        RequireRestartCompleted("open-shell");
        if (!File.Exists(OpenShellExecutable)) return false;
        var version = FileVersionInfo.GetVersionInfo(OpenShellExecutable);
        if ((version.FileMajorPart, version.FileMinorPart, version.FileBuildPart) != (4, 4, 198))
            throw new InvalidOperationException(UiText.Get("ThemePreparation.ADifferentOpenShellVersionIsInstalled"));
        return File.Exists(OpenShellClassicExplorer);
    }

    public static bool SecureUxReady(string content)
    {
        RequireRestartCompleted("secureuxtheme");
        try { XpRuntime.VerifyInstalled(content); return true; }
        catch (InvalidOperationException) { return false; }
    }

    internal static bool OpenGlassInstalled() => File.Exists(OpenGlassExecutable);

    public static bool OpenGlassProcessRunning()
    {
        foreach (var process in Process.GetProcessesByName("OpenGlassHost"))
        {
            using (process) return true;
        }
        return false;
    }

    internal static bool OpenGlassReady() => OpenGlassInstalled() && OpenGlassProcessRunning();

    private async Task PrepareOpenGlassAsync(IProgress<string>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        progress?.Report(UiText.Format("ThemePreparation.Checking0", "OpenGlass"));
        if (OpenGlassProcessRunning())
        {
            progress?.Report(UiText.Format("ThemePreparation.0ACompatibleVersionIsAlreadyInstalled", "OpenGlass"));
            return;
        }
        if (OpenGlassInstalled())
        {
            progress?.Report(UiText.Get("ThemePreparation.StartingOpenGlass"));
            WinMimLog.Info("ThemePreparation", "Enabling auto-start and starting OpenGlassHost service.");
            var scStart = new ProcessStartInfo(Path.Combine(SystemDirectory, "cmd.exe"))
            {
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = "/c sc.exe config OpenGlassHost start= auto & sc.exe start OpenGlassHost"
            };
            Process scProc;
            try { scProc = Process.Start(scStart) ?? throw new IOException(UiText.Get("ThemePreparation.WindowsInstallerDidNotStart")); }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223)
            { throw new OperationCanceledException(UiText.Get("ThemePreparation.UACApprovalWasCanceledTheVerifiedPackage"), error); }
            using (scProc) { await scProc.WaitForExitAsync(); }
            for (int i = 0; i < 40 && !OpenGlassProcessRunning(); i++)
                await Task.Delay(250, token);
            if (!OpenGlassProcessRunning())
                throw new IOException(UiText.Format("ThemePreparation.0TheExpectedComponentWasNotFound", "OpenGlass"));
            progress?.Report(UiText.Format("ThemePreparation.0InstalledVersionVerified", "OpenGlass"));
            return;
        }

        var package = ReadApprovedDependency("openglass");
        string downloaded;
        try { downloaded = await new PackageCache(Cache).DownloadAsync(package, progress, token); }
        catch (HttpRequestException error) { throw new IOException(UiText.Format("ThemePreparation.0TheOfficialSourceIsUnavailableRetry", package.Name), error); }
        catch (TaskCanceledException error) when (!token.IsCancellationRequested) { throw new IOException(UiText.Format("ThemePreparation.0TheDownloadTimedOutYouCan", package.Name), error); }
        token.ThrowIfCancellationRequested();

        using var verified = PackageCache.OpenVerified(downloaded, package.Sha256);
        progress?.Report(UiText.Format("ThemePreparation.0WindowsMayAskForAdministratorApproval", package.Name));
        var install = new ProcessStartInfo(downloaded)
        { Verb = "runas", UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(downloaded)! };
        foreach (string arg in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART" })
            install.ArgumentList.Add(arg);
        Process setup;
        try { setup = Process.Start(install) ?? throw new IOException(UiText.Get("ThemePreparation.WindowsInstallerDidNotStart")); }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223)
        { throw new OperationCanceledException(UiText.Get("ThemePreparation.UACApprovalWasCanceledTheVerifiedPackage"), error); }
        using (setup)
        {
            await setup.WaitForExitAsync();
            if (setup.ExitCode != 0)
                throw new IOException(UiText.Format("ThemePreparation.0WindowsInstallerExitedWithCode1", package.Name, setup.ExitCode));
        }
        for (int i = 0; i < 40 && !OpenGlassProcessRunning(); i++)
            await Task.Delay(250, token);
        if (!OpenGlassProcessRunning())
            throw new IOException(UiText.Format("ThemePreparation.0TheExpectedComponentWasNotFound", package.Name));
        progress?.Report(UiText.Format("ThemePreparation.0InstalledVersionVerified", package.Name));
    }

    private async Task PrepareDependencyAsync(string id, Func<bool> isReady, IProgress<string>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        progress?.Report(UiText.Format("ThemePreparation.Checking0", id));
        if (isReady())
        {
            progress?.Report(UiText.Format("ThemePreparation.0ACompatibleVersionIsAlreadyInstalled", id));
            return;
        }
        bool shell = id == "open-shell";
        bool addingExplorerOnly = shell && IsCompatibleOpenShellMissingExplorer();
        if (!shell && new[] { "SecureUxTheme.dll", "SecureUxTheme4.dll" }.Any(name => File.Exists(Path.Combine(SystemDirectory, name))))
            throw new InvalidOperationException(UiText.Get("ThemePreparation.AnotherSecureUxThemeVersionIsInstalledAutomaticMigration"));
        if (shell && OpenShellRegistered() && !addingExplorerOnly)
            throw new InvalidOperationException(UiText.Get("ThemePreparation.AnExistingOrIncompleteOpenShellInstallation"));

        var package = ReadApprovedDependency(id);
        string downloaded;
        try { downloaded = await new PackageCache(Cache).DownloadAsync(package, progress, token); }
        catch (HttpRequestException error) { throw new IOException(UiText.Format("ThemePreparation.0TheOfficialSourceIsUnavailableRetry", package.Name), error); }
        catch (TaskCanceledException error) when (!token.IsCancellationRequested) { throw new IOException(UiText.Format("ThemePreparation.0TheDownloadTimedOutYouCan", package.Name), error); }
        token.ThrowIfCancellationRequested();

        Directory.CreateDirectory(State);
        long boot = BootTime();
        string staging = Path.Combine(State, "install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            string msi = downloaded;
            string msiHash = package.Sha256;
            if (shell)
            {
                // The bootstrapper runs without elevation. Only the pinned extracted MSI reaches Windows Installer.
                using var source = PackageCache.OpenVerified(downloaded, package.Sha256);
                var extract = new ProcessStartInfo(downloaded) { WorkingDirectory = staging, UseShellExecute = false, CreateNoWindow = true };
                extract.ArgumentList.Add("extract64");
                using var extractor = Process.Start(extract) ?? throw new IOException(UiText.Get("ThemePreparation.CouldNotExtractTheOpenShellMSI"));
                await extractor.WaitForExitAsync();
                if (extractor.ExitCode != 0) throw new IOException(UiText.Get("ThemePreparation.OpenShellFailedToExtractTheX64"));
                msi = SafePath.Under(staging, OpenShellMsi);
                msiHash = OpenShellMsiHash;
            }

            using var verified = PackageCache.OpenVerified(msi, msiHash);
            token.ThrowIfCancellationRequested();
            if (shell) CheckOpenShellStartup();
            progress?.Report(UiText.Format("ThemePreparation.0WindowsMayAskForAdministratorApproval", package.Name));
            var start = new ProcessStartInfo(Path.Combine(SystemDirectory, "msiexec.exe"))
            { Verb = "runas", UseShellExecute = true, WorkingDirectory = SystemDirectory };
            foreach (string argument in new[] { "/i", msi, "/quiet", "/norestart" }) start.ArgumentList.Add(argument);
            if (shell)
            {
                start.ArgumentList.Add("ADDLOCAL=StartMenu,ClassicExplorer");
                if (addingExplorerOnly)
                    start.ArgumentList.Add("REINSTALLMODE=vomus");
                start.ArgumentList.Add("NOSTART=1");
            }
            Process installer;
            try { installer = Process.Start(start) ?? throw new IOException(UiText.Get("ThemePreparation.WindowsInstallerDidNotStart")); }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223)
            { throw new OperationCanceledException(UiText.Get("ThemePreparation.UACApprovalWasCanceledTheVerifiedPackage"), error); }
            using (installer)
            {
                await installer.WaitForExitAsync();
                if (installer.ExitCode is 3010 or 1641)
                {
                    JsonFile.Write(RestartMarker(id), new PendingRestart(boot));
                    if (shell) SetOpenShellStartupDefault();
                    throw new InvalidOperationException(UiText.Format("ThemePreparation.0ARestartIsRequiredToFinish", package.Name));
                }
                if (installer.ExitCode == 1602) throw new OperationCanceledException(UiText.Get("ThemePreparation.InstallationWasCanceledTheVerifiedPackageIs"));
                if (installer.ExitCode != 0) throw new IOException(UiText.Format("ThemePreparation.0WindowsInstallerExitedWithCode1", package.Name, installer.ExitCode));
            }
            if (!isReady()) throw new IOException(UiText.Format("ThemePreparation.0TheExpectedComponentWasNotFound", package.Name));
            if (shell) SetOpenShellStartupDefault();
            progress?.Report(UiText.Format("ThemePreparation.0InstalledVersionVerified", package.Name));
            token.ThrowIfCancellationRequested();
        }
        finally
        {
            foreach (var name in new[] { OpenShellMsi })
            {
                string item = SafePath.Under(staging, name);
                try { File.Delete(item); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            try { Directory.Delete(staging); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private Dependency ReadApprovedDependency(string id)
    {
        // The installed lock and the runtime catalog must agree. Only approved adapters can install a package.
        string root = Path.GetDirectoryName(content) ?? throw new InvalidDataException(UiText.Get("ThemePreparation.WinMimSInstallationFolderIsMissing"));
        var pinned = JsonFile.Read<DependencyLock>(SafePath.Under(root, "third-party.lock.json")).OptionalDependencies
            .SingleOrDefault(item => item.Id == id) ?? throw new InvalidDataException(UiText.Get("ThemePreparation.TheVendorIsNotApprovedInThe"));
        var catalog = new ContentStore(content).Load().Dependencies.Single(item => item.Id == id);
        var (repo, version, name, hash) = id switch
        {
            "open-shell" => ("Open-Shell/Open-Shell-Menu", "4.4.198", "OpenShellSetup_4_4_198.exe", "a4d2d4459de55b5e962ba2a14f7bb794170511649138173dfa72949837b48c3f"),
            "secureuxtheme" => ("namazso/SecureUxTheme", "4.0.0", "SecureUxTheme_x64.msi", "af6ab67e0a283a0138b827b6731d5bb1f4ffc59e6d905f1c41567eb3305a9537"),
            "openglass" => ("ALTaleX531/OpenGlass", "3.0.2.3749", "OpenGlassSetup.Signed.exe", "191553cf594af2459631a8d00a48ffe0375868210f5e84c60ff75a668529405f"),
            _ => throw new InvalidDataException(UiText.Get("ThemePreparation.TheVendorIsNotApprovedInThe"))
        };
        if (pinned.SourceUrl != $"https://github.com/{repo}" || pinned.Version != version || pinned.FileName != name ||
            pinned.DownloadUrl != $"{pinned.SourceUrl}/releases/download/v{version}/{name}" || catalog.Version != version ||
            catalog.DownloadUrl != pinned.DownloadUrl || catalog.Sha256 != pinned.Sha256 || pinned.Sha256 != hash || catalog.FileName != name)
            throw new InvalidDataException(UiText.Get("ThemePreparation.PackageMetadataDoesNotMatchTheApproved"));
        return pinned;
    }

    private static bool OpenShellRegistered()
    {
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            using var hive = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
            using var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstall == null) continue;
            foreach (string name in uninstall.GetSubKeyNames())
            {
                using var product = uninstall.OpenSubKey(name);
                if (product?.GetValue("DisplayName") is string display && display.StartsWith("Open-Shell", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    // StartMenu registers an autorun. NOSTART suppresses immediate launch, and -autorun
    // honors the profile's AutoStart value on subsequent logons.
    private static void CheckOpenShellStartup()
    {
        using var settings = Registry.CurrentUser.OpenSubKey(OpenShellSettings);
        var existing = settings?.GetValue("AutoStart");
        if (existing is not null and not 0)
            throw new InvalidOperationException(UiText.Get("ThemePreparation.AUserDefinedOpenShellStartupSetting"));
    }

    private static void SetOpenShellStartupDefault()
    {
        using var settings = Registry.CurrentUser.CreateSubKey(OpenShellSettings);
        if (settings.GetValue("AutoStart") == null) settings.SetValue("AutoStart", 0, RegistryValueKind.DWord);
    }

    private static string RestartMarker(string id) => SafePath.Under(State, id + ".restart.json");
    private static void RequireRestartCompleted(string id)
    {
        string path = RestartMarker(id);
        if (File.Exists(path) && !RestartCompleted(path, BootTime()))
            throw new InvalidOperationException(UiText.Format("ThemePreparation.0RestartWindowsThenCheckTheRequirements", id));
    }

    internal static bool RestartCompleted(string path, long currentBoot)
    {
        var marker = JsonFile.Read<JsonElement>(path);
        // Preview 0.1.6 wrote a boot environment GUID. Its file time is the
        // last known time the original installation requested a restart.
        long previousBoot = marker.ValueKind == JsonValueKind.String && marker.TryGetGuid(out _)
            ? File.GetLastWriteTimeUtc(path).ToFileTimeUtc()
            : marker.Deserialize<PendingRestart>(JsonFile.Options)?.BootTime ?? 0;
        return previousBoot > 0 && currentBoot > previousBoot;
    }

    private sealed record PendingRestart(long BootTime);

    // SystemTimeOfDayInformation begins with the NT boot timestamp. The boot
    // environment GUID identifies the boot environment and can survive Restart.
    private static long BootTime()
    {
        byte[] info = new byte[48];
        if (NtQuerySystemInformation(3, info, info.Length, out _) != 0 || BitConverter.ToInt64(info) <= 0)
            throw new IOException(UiText.Get("ThemePreparation.CouldNotDetermineWhetherWindowsWasRestarted"));
        return BitConverter.ToInt64(info);
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int informationClass, [Out] byte[] data, int size, out int written);

    private sealed class DependencyLock
    {
        public Dependency[] OptionalDependencies { get; set; } = [];
    }
}
