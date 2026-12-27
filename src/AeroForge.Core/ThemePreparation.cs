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

    internal sealed record OpenGlassShortcutRestoreResult(
        string[] Restored,
        string[] Conflicts,
        string[] Errors);

    internal sealed record OpenGlassShortcutCleanupResult(
        string[] RemovedAndBackedUp,
        string[] PreservedPreExisting,
        string[] PreservedForeign,
        string[] AccessDeniedErrors);

    private sealed record OpenGlassShortcutBackupMetadata(
        string OriginalPath,
        string BackupFileName,
        string Sha256,
        DateTimeOffset BackedUpUtc);

    private static string[] DefaultDesktopFolders() =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
    ];

    internal static Dictionary<string, bool> CaptureOpenGlassShortcutSnapshot(IEnumerable<string> desktopFolders)
    {
        var snapshot = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in desktopFolders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            string lnk = Path.Combine(folder, "Configure OpenGlass.lnk");
            snapshot[lnk] = File.Exists(lnk);
        }
        return snapshot;
    }

    internal static bool TryReadShortcutTarget(string path, out string targetPath)
    {
        targetPath = "";
        try
        {
            if (!File.Exists(path) || !Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                return false;
            var info = new FileInfo(path);
            if (info.Length < 76 || info.Length > 262144)
                return false;
            byte[] data = File.ReadAllBytes(path);
            if (BitConverter.ToUInt32(data, 0) != 76u)
                return false;
            var clsid = new Guid(data.AsSpan(4, 16));
            if (clsid != new Guid("00021401-0000-0000-C000-000000000046"))
                return false;

            uint flags = BitConverter.ToUInt32(data, 20);
            bool isUnicode = (flags & 0x80u) != 0;
            int offset = 76;

            if ((flags & 0x01u) != 0) // HasLinkTargetIDList
            {
                if (offset + 2 > data.Length) return false;
                int idListSize = BitConverter.ToUInt16(data, offset);
                offset += 2 + idListSize;
                if (offset > data.Length) return false;
            }

            static string ReadNullTerminatedAnsi(byte[] buf, int start, int limit)
            {
                if (start < 0 || start >= limit) return "";
                int end = start;
                while (end < limit && buf[end] != 0) end++;
                return System.Text.Encoding.Default.GetString(buf, start, end - start);
            }

            static string ReadNullTerminatedUnicode(byte[] buf, int start, int limit)
            {
                if (start < 0 || start + 2 > limit) return "";
                int end = start;
                while (end + 1 < limit && (buf[end] != 0 || buf[end + 1] != 0)) end += 2;
                return System.Text.Encoding.Unicode.GetString(buf, start, end - start);
            }

            if ((flags & 0x02u) != 0) // HasLinkInfo
            {
                if (offset + 28 > data.Length) return false;
                int linkInfoStart = offset;
                int linkInfoSize = BitConverter.ToInt32(data, linkInfoStart);
                int linkInfoHeaderSize = BitConverter.ToInt32(data, linkInfoStart + 4);
                uint linkInfoFlags = BitConverter.ToUInt32(data, linkInfoStart + 8);
                int linkInfoEnd = linkInfoStart + linkInfoSize;
                if (linkInfoSize < 28 || linkInfoHeaderSize < 28 || linkInfoEnd > data.Length)
                    return false;
                if ((linkInfoFlags & 0x01u) != 0) // VolumeIDAndLocalBasePath
                {
                    if (linkInfoHeaderSize >= 36 && linkInfoStart + 36 <= linkInfoEnd)
                    {
                        int baseUniOff = BitConverter.ToInt32(data, linkInfoStart + 28);
                        int suffixUniOff = BitConverter.ToInt32(data, linkInfoStart + 32);
                        if (baseUniOff > 0)
                        {
                            string baseUni = ReadNullTerminatedUnicode(data, linkInfoStart + baseUniOff, linkInfoEnd);
                            string suffixUni = suffixUniOff > 0 ? ReadNullTerminatedUnicode(data, linkInfoStart + suffixUniOff, linkInfoEnd) : "";
                            string combined = baseUni + suffixUni;
                            if (!string.IsNullOrWhiteSpace(combined))
                            {
                                targetPath = combined;
                                return true;
                            }
                        }
                    }
                    int baseAnsiOff = BitConverter.ToInt32(data, linkInfoStart + 16);
                    int suffixAnsiOff = BitConverter.ToInt32(data, linkInfoStart + 24);
                    if (baseAnsiOff > 0)
                    {
                        string baseAnsi = ReadNullTerminatedAnsi(data, linkInfoStart + baseAnsiOff, linkInfoEnd);
                        string suffixAnsi = suffixAnsiOff > 0 ? ReadNullTerminatedAnsi(data, linkInfoStart + suffixAnsiOff, linkInfoEnd) : "";
                        string combined = baseAnsi + suffixAnsi;
                        if (!string.IsNullOrWhiteSpace(combined))
                        {
                            targetPath = combined;
                            return true;
                        }
                    }
                }
                offset = linkInfoEnd;
            }

            // Skip StringData entries to reach ExtraData blocks.
            foreach (uint bit in new[] { 0x04u, 0x08u, 0x10u, 0x20u, 0x40u })
            {
                if ((flags & bit) == 0) continue;
                if (offset + 2 > data.Length) return false;
                int charCount = BitConverter.ToUInt16(data, offset);
                offset += 2 + charCount * (isUnicode ? 2 : 1);
                if (offset > data.Length) return false;
            }

            // Inspect ExtraData for EnvironmentVariableDataBlock (0xA0000001).
            while (offset + 4 <= data.Length)
            {
                uint blockSize = BitConverter.ToUInt32(data, offset);
                if (blockSize < 4) break;
                if (offset + blockSize > data.Length) break;
                if (blockSize >= 0x314u && offset + 8 <= data.Length && BitConverter.ToUInt32(data, offset + 4) == 0xA0000001u)
                {
                    string uni = ReadNullTerminatedUnicode(data, offset + 8 + 260, offset + 8 + 260 + 520);
                    string ansi = ReadNullTerminatedAnsi(data, offset + 8, offset + 8 + 260);
                    string candidate = !string.IsNullOrWhiteSpace(uni) ? uni : ansi;
                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        targetPath = candidate;
                        return true;
                    }
                }
                offset += (int)blockSize;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsOpenGlassShortcutFile(string path, string? openGlassDirectory = null)
    {
        if (!TryReadShortcutTarget(path, out string rawTarget))
            return false;
        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(rawTarget.Trim());
            if (!Path.IsPathFullyQualified(expanded))
                return false;
            string targetFull = Path.GetFullPath(expanded);
            string baseDir = openGlassDirectory ?? Path.GetDirectoryName(OpenGlassExecutable) ?? "";
            if (string.IsNullOrWhiteSpace(baseDir))
                return false;
            string normalizedDir = Path.GetFullPath(baseDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return targetFull.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    internal static OpenGlassShortcutCleanupResult CleanupNewOpenGlassDesktopShortcuts(
        IReadOnlyDictionary<string, bool> beforeSnapshot,
        string openGlassDirectory,
        string backupDirectory)
    {
        var removed = new List<string>();
        var preExisting = new List<string>();
        var foreign = new List<string>();
        var errors = new List<string>();

        foreach (var (lnk, existedBefore) in beforeSnapshot)
        {
            if (existedBefore)
            {
                preExisting.Add(lnk);
                continue;
            }
            if (!File.Exists(lnk))
                continue;
            if (!IsOpenGlassShortcutFile(lnk, openGlassDirectory))
            {
                foreign.Add(lnk);
                WinMimLog.Warn("ThemePreparation", $"Preserved unrecognized desktop shortcut '{lnk}'.");
                continue;
            }
            string? backupPath = null;
            string? metaPath = null;
            try
            {
                byte[] bytes = File.ReadAllBytes(lnk);
                string hash = Hashing.Bytes(bytes);
                Directory.CreateDirectory(backupDirectory);
                string id = Guid.NewGuid().ToString("N");
                string backupFile = id + ".lnk";
                backupPath = SafePath.Under(backupDirectory, backupFile);
                metaPath = SafePath.Under(backupDirectory, id + ".json");
                File.WriteAllBytes(backupPath, bytes);
                JsonFile.Write(metaPath,
                    new OpenGlassShortcutBackupMetadata(lnk, backupFile, hash, DateTimeOffset.UtcNow));
                File.Delete(lnk);
                removed.Add(lnk);
                WinMimLog.Info("ThemePreparation", $"Backed up and removed newly created OpenGlass shortcut '{lnk}' (sha256={hash[..12]}...).");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                if (backupPath is not null) { try { File.Delete(backupPath); } catch { } }
                if (metaPath is not null) { try { File.Delete(metaPath); } catch { } }
                errors.Add($"{lnk}: {ex.Message}");
                WinMimLog.Warn("ThemePreparation", $"Could not remove desktop shortcut '{lnk}'.", ex);
            }
        }

        return new OpenGlassShortcutCleanupResult(removed.ToArray(), preExisting.ToArray(), foreign.ToArray(), errors.ToArray());
    }

    internal static OpenGlassShortcutRestoreResult RestoreOpenGlassShortcutBackupsDetailed(
        string backupDirectory,
        Action<string, byte[]>? writeTempFile = null)
    {
        if (!Directory.Exists(backupDirectory))
            return new([], [], []);
        var restored = new List<string>();
        var conflicts = new List<string>();
        var errors = new List<string>();
        foreach (string metaPath in Directory.EnumerateFiles(backupDirectory, "*.json"))
        {
            try
            {
                var meta = JsonFile.Read<OpenGlassShortcutBackupMetadata>(metaPath);
                if (string.IsNullOrWhiteSpace(meta.OriginalPath) || string.IsNullOrWhiteSpace(meta.BackupFileName))
                {
                    errors.Add($"{metaPath}: Invalid backup metadata.");
                    continue;
                }
                string backupPath = SafePath.Under(backupDirectory, meta.BackupFileName);
                if (!File.Exists(backupPath))
                {
                    errors.Add($"{meta.OriginalPath}: Backup file missing ({meta.BackupFileName}).");
                    continue;
                }
                byte[] bytes = File.ReadAllBytes(backupPath);
                if (!string.Equals(Hashing.Bytes(bytes), meta.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    WinMimLog.Warn("ThemePreparation", $"Backup checksum mismatch for '{meta.OriginalPath}'.");
                    errors.Add($"{meta.OriginalPath}: Backup checksum mismatch.");
                    continue;
                }
                string targetFull = Path.GetFullPath(meta.OriginalPath);
                if (File.Exists(targetFull))
                {
                    WinMimLog.Warn("ThemePreparation", $"Restore conflict: '{meta.OriginalPath}' already exists; preserved existing file and backup.");
                    conflicts.Add(meta.OriginalPath);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(targetFull)!);
                string tempPath = targetFull + "." + Guid.NewGuid().ToString("N") + ".winmim.tmp";
                try
                {
                    if (writeTempFile is not null)
                    {
                        writeTempFile(tempPath, bytes);
                    }
                    else
                    {
                        using var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        stream.Write(bytes);
                        stream.Flush(true);
                    }
                    if (!string.Equals(Hashing.File(tempPath), meta.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        WinMimLog.Warn("ThemePreparation", $"Temporary restored shortcut checksum mismatch for '{meta.OriginalPath}'; backup preserved.");
                        errors.Add($"{meta.OriginalPath}: Restored temp file verification failed.");
                        continue;
                    }
                    try
                    {
                        File.Move(tempPath, targetFull, overwrite: false);
                    }
                    catch (IOException) when (File.Exists(targetFull))
                    {
                        WinMimLog.Warn("ThemePreparation", $"Restore conflict (concurrent): '{meta.OriginalPath}' already exists; preserved existing file and backup.");
                        conflicts.Add(meta.OriginalPath);
                        continue;
                    }
                }
                finally
                {
                    if (File.Exists(tempPath))
                    {
                        try { File.Delete(tempPath); } catch { }
                    }
                }
                if (!string.Equals(Hashing.File(targetFull), meta.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    WinMimLog.Warn("ThemePreparation", $"Restored shortcut checksum verification failed for '{meta.OriginalPath}'; backup preserved.");
                    errors.Add($"{meta.OriginalPath}: Restored file verification failed.");
                    continue;
                }
                File.Delete(backupPath);
                File.Delete(metaPath);
                restored.Add(meta.OriginalPath);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidDataException or System.Security.SecurityException)
            {
                WinMimLog.Warn("ThemePreparation", $"Could not restore OpenGlass shortcut backup '{metaPath}'.", ex);
                errors.Add($"{metaPath}: {ex.Message}");
            }
        }
        return new(restored.ToArray(), conflicts.ToArray(), errors.ToArray());
    }

    internal static int RestoreOpenGlassShortcutBackups(string backupDirectory) =>
        RestoreOpenGlassShortcutBackupsDetailed(backupDirectory).Restored.Length;

    private static string OpenGlassShortcutBackupDirectory => Path.Combine(State, "OpenGlassShortcutBackup");

    private async Task PrepareOpenGlassAsync(IProgress<string>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        progress?.Report(UiText.Format("ThemePreparation.Checking0", "OpenGlass"));
        var shortcutSnapshot = CaptureOpenGlassShortcutSnapshot(DefaultDesktopFolders());
        int preExistingShortcuts = shortcutSnapshot.Values.Count(v => v);
        if (OpenGlassProcessRunning())
        {
            WinMimLog.Info("ThemePreparation", $"OpenGlass already running; preserved {preExistingShortcuts} existing desktop shortcut(s).");
            progress?.Report(UiText.Format("ThemePreparation.0ACompatibleVersionIsAlreadyInstalled", "OpenGlass"));
            return;
        }
        if (OpenGlassInstalled())
        {
            WinMimLog.Info("ThemePreparation", $"OpenGlass already installed; preserved {preExistingShortcuts} existing desktop shortcut(s).");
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
        foreach (string arg in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/MERGETASKS=\"!desktopicon\"" })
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
        var cleanupResult = CleanupNewOpenGlassDesktopShortcuts(
            shortcutSnapshot,
            Path.GetDirectoryName(OpenGlassExecutable)!,
            OpenGlassShortcutBackupDirectory);
        if (cleanupResult.RemovedAndBackedUp.Length > 0 || cleanupResult.PreservedPreExisting.Length > 0 || cleanupResult.PreservedForeign.Length > 0)
        {
            WinMimLog.Info("ThemePreparation",
                $"OpenGlass desktop shortcut summary: removed={cleanupResult.RemovedAndBackedUp.Length}, preservedExisting={cleanupResult.PreservedPreExisting.Length}, preservedForeign={cleanupResult.PreservedForeign.Length}, errors={cleanupResult.AccessDeniedErrors.Length}.");
        }
        if (cleanupResult.AccessDeniedErrors.Length > 0)
        {
            WinMimLog.Warn("ThemePreparation", "Some newly created OpenGlass shortcuts could not be removed: " + string.Join("; ", cleanupResult.AccessDeniedErrors));
            progress?.Report(UiText.Format("ThemePreparation.OpenGlassShortcutCleanupPending", cleanupResult.AccessDeniedErrors.Length));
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
