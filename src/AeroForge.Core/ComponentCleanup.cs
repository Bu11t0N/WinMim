using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AeroForge.Core;

public sealed record InstalledThirdParty(
    string Id,
    string DisplayName,
    string Version,
    string? ProductCode,
    string? UninstallerPath);

public sealed record CleanupInventory(
    InstalledThirdParty? OpenShell,
    InstalledThirdParty? SecureUxTheme,
    InstalledThirdParty? OpenGlass,
    long DownloadedFilesBytes,
    long AppDataBytes,
    bool HasDownloadedFiles,
    bool HasAppData);

public sealed record CleanupSelection(
    bool RemoveOpenShell = false,
    bool RemoveSecureUxTheme = false,
    bool RemoveOpenGlass = false,
    bool RemoveDownloadedFiles = false,
    bool RemoveAppData = false)
{
    public bool AnySelected =>
        RemoveOpenShell || RemoveSecureUxTheme || RemoveOpenGlass || RemoveDownloadedFiles || RemoveAppData;

    public bool RequiresElevation =>
        RemoveOpenShell || RemoveSecureUxTheme || RemoveOpenGlass || RemoveAppData;
}

public sealed record CleanupReport(string[] Removed, string[] Errors, bool RebootRecommended);

[SupportedOSPlatform("windows")]
public static partial class ComponentCleanup
{
    [GeneratedRegex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$")]
    private static partial Regex GuidRegex();

    public static string DefaultUserDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AeroForge");

    public static string DefaultMachineDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinMim");

    public static string[] DownloadedFilePaths(string userDataDir, string machineDataDir) =>
    [
        Path.Combine(machineDataDir, "Packs"),
        Path.Combine(userDataDir, "Preparation"),
        Path.Combine(userDataDir, "Updates"),
        Path.Combine(userDataDir, "Downloads")
    ];

    internal static bool IsValidProductCode(string? value) =>
        !string.IsNullOrWhiteSpace(value) && GuidRegex().IsMatch(value.Trim());

    public static CleanupInventory Inspect(string? userDataDir = null, string? machineDataDir = null)
    {
        string userDir = Path.GetFullPath(userDataDir ?? DefaultUserDataDirectory);
        string machineDir = Path.GetFullPath(machineDataDir ?? DefaultMachineDataDirectory);

        InstalledThirdParty? openShell = FindMsiProduct("open-shell", "Open-Shell");
        InstalledThirdParty? secureUx = FindMsiProduct("secureuxtheme", "SecureUxTheme");
        InstalledThirdParty? openGlass = FindOpenGlass();

        var downloadedPaths = DownloadedFilePaths(userDir, machineDir);
        long downloadedBytes = 0;
        bool hasDownloaded = false;
        foreach (string path in downloadedPaths)
        {
            if (!Directory.Exists(path)) continue;
            hasDownloaded = true;
            downloadedBytes += ComputeDirectoryBytes(path);
        }

        var excludedSet = new HashSet<string>(downloadedPaths.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        long appDataBytes = 0;
        bool hasAppData = false;
        foreach (string root in new[] { userDir, machineDir })
        {
            if (!Directory.Exists(root)) continue;
            hasAppData = true;
            appDataBytes += ComputeDirectoryBytes(root, excludedSet);
        }

        return new CleanupInventory(openShell, secureUx, openGlass, downloadedBytes, appDataBytes, hasDownloaded, hasAppData);
    }

    private static InstalledThirdParty? FindMsiProduct(string id, string displayPrefix)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstall is null) continue;
            foreach (string subName in uninstall.GetSubKeyNames())
            {
                using var item = uninstall.OpenSubKey(subName);
                if (item?.GetValue("DisplayName") is not string display) continue;
                if (!display.StartsWith(displayPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                string version = item.GetValue("DisplayVersion") as string ?? "";
                string? productCode = IsValidProductCode(subName) ? subName.Trim() : null;
                if (productCode is null && item.GetValue("UninstallString") is string uninstallCmd)
                {
                    int open = uninstallCmd.IndexOf('{');
                    int close = open >= 0 ? uninstallCmd.IndexOf('}', open) : -1;
                    if (open >= 0 && close > open)
                    {
                        string candidate = uninstallCmd[open..(close + 1)];
                        if (IsValidProductCode(candidate))
                            productCode = candidate;
                    }
                }
                if (productCode is not null)
                    return new InstalledThirdParty(id, display, version, productCode, null);
            }
        }
        return null;
    }

    private static InstalledThirdParty? FindOpenGlass()
    {
        string[] allowedRoots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        ];

        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstall is null) continue;
            foreach (string subName in uninstall.GetSubKeyNames())
            {
                using var item = uninstall.OpenSubKey(subName);
                if (item?.GetValue("DisplayName") is not string display) continue;
                if (!display.StartsWith("OpenGlass", StringComparison.OrdinalIgnoreCase)) continue;
                string version = item.GetValue("DisplayVersion") as string ?? "";
                string? uninsPath = ExtractValidatedOpenGlassUninstaller(item.GetValue("UninstallString") as string, allowedRoots);
                if (uninsPath is not null)
                    return new InstalledThirdParty("openglass", display, version, null, uninsPath);
            }
        }

        foreach (string root in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            string fallback = Path.Combine(root, "OpenGlass", "unins000.exe");
            if (File.Exists(fallback))
                return new InstalledThirdParty("openglass", "OpenGlass", "", null, Path.GetFullPath(fallback));
        }

        return null;
    }

    private static string? ExtractValidatedOpenGlassUninstaller(string? rawCommand, string[] allowedProgramRoots)
    {
        if (string.IsNullOrWhiteSpace(rawCommand)) return null;
        string trimmed = rawCommand.Trim();
        string path;
        if (trimmed.StartsWith('"'))
        {
            int end = trimmed.IndexOf('"', 1);
            if (end < 0) return null;
            path = trimmed[1..end];
        }
        else
        {
            int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx < 0) return null;
            path = trimmed[..(exeIdx + 4)];
        }
        try
        {
            string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
            if (!Path.GetFileName(full).StartsWith("unins", StringComparison.OrdinalIgnoreCase)
                || !full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return null;
            bool inOpenGlass = allowedProgramRoots
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => Path.GetFullPath(Path.Combine(r, "OpenGlass")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
                .Any(prefix => full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            return inOpenGlass && File.Exists(full) ? full : null;
        }
        catch { return null; }
    }

    private static long ComputeDirectoryBytes(string root, HashSet<string>? excludedDirs = null)
    {
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(root));
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            if (excludedDirs is not null && excludedDirs.Contains(dir.TrimEnd(Path.DirectorySeparatorChar)))
                continue;
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir))
                {
                    try { total += new FileInfo(file).Length; } catch { }
                }
                foreach (string sub in Directory.EnumerateDirectories(dir))
                {
                    string subFull = Path.GetFullPath(sub).TrimEnd(Path.DirectorySeparatorChar);
                    if (excludedDirs is not null && excludedDirs.Contains(subFull))
                        continue;
                    stack.Push(subFull);
                }
            }
            catch { }
        }
        return total;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} Б";
        if (bytes < 1024 * 1024) return $"{bytes / 1024d:0.#} КБ";
        return $"{bytes / (1024d * 1024d):0.#} МБ";
    }

    public static async Task<CleanupReport> ExecuteInProcessAsync(
        CleanupSelection selection,
        IProgress<string>? progress = null,
        string? userDataDir = null,
        string? machineDataDir = null)
    {
        string userDir = Path.GetFullPath(userDataDir ?? DefaultUserDataDirectory);
        string machineDir = Path.GetFullPath(machineDataDir ?? DefaultMachineDataDirectory);
        var inventory = Inspect(userDir, machineDir);
        var removed = new List<string>();
        var errors = new List<string>();
        bool rebootRecommended = false;

        string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string msiexec = Path.Combine(sysDir, "msiexec.exe");
        string sc = Path.Combine(sysDir, "sc.exe");

        if (selection.RemoveOpenGlass && inventory.OpenGlass?.UninstallerPath is string ogUnins)
        {
            progress?.Report("OpenGlass...");
            try
            {
                await RunProcessAsync(sc, ["config", "OpenGlassHost", "start=", "demand"], 15000);
                await RunProcessAsync(sc, ["stop", "OpenGlassHost"], 15000);
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline && ThemePreparation.OpenGlassProcessRunning())
                    await Task.Delay(200);
                int exit = await RunProcessAsync(ogUnins, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"], 120000);
                if (exit is 0 or 3010)
                {
                    if (exit == 3010) rebootRecommended = true;
                    DeleteOpenGlassDesktopShortcut();
                    removed.Add("OpenGlass");
                }
                else
                {
                    errors.Add($"OpenGlass: exit code {exit}");
                }
            }
            catch (Exception ex) { errors.Add($"OpenGlass: {ex.Message}"); }
        }

        if (selection.RemoveOpenShell && IsValidProductCode(inventory.OpenShell?.ProductCode))
        {
            progress?.Report("Open-Shell...");
            try
            {
                DesktopController.StopOpenShell();
                int exit = await RunProcessAsync(msiexec, ["/x", inventory.OpenShell!.ProductCode!, "/qn", "/norestart", "REBOOT=ReallySuppress"], 180000);
                if (exit is 0 or 3010)
                {
                    if (exit == 3010) rebootRecommended = true;
                    removed.Add("Open-Shell");
                }
                else
                {
                    errors.Add($"Open-Shell: msiexec exit code {exit}");
                }
            }
            catch (Exception ex) { errors.Add($"Open-Shell: {ex.Message}"); }
        }

        if (selection.RemoveSecureUxTheme && IsValidProductCode(inventory.SecureUxTheme?.ProductCode))
        {
            progress?.Report("SecureUxTheme...");
            try
            {
                int exit = await RunProcessAsync(msiexec, ["/x", inventory.SecureUxTheme!.ProductCode!, "/qn", "/norestart", "REBOOT=ReallySuppress"], 180000);
                if (exit is 0 or 3010)
                {
                    rebootRecommended = true;
                    removed.Add("SecureUxTheme");
                }
                else
                {
                    errors.Add($"SecureUxTheme: msiexec exit code {exit}");
                }
            }
            catch (Exception ex) { errors.Add($"SecureUxTheme: {ex.Message}"); }
        }

        if (selection.RemoveDownloadedFiles)
        {
            progress?.Report("Cache & Packs...");
            foreach (string path in DownloadedFilePaths(userDir, machineDir))
            {
                try
                {
                    if (!Directory.Exists(path)) continue;
                    Directory.Delete(path, recursive: true);
                    removed.Add(path);
                }
                catch (Exception ex) { errors.Add($"{path}: {ex.Message}"); }
            }
        }

        if (selection.RemoveAppData)
        {
            progress?.Report("AppData...");
            try { AppAutostart.SetEnabled(false); } catch { }
            foreach (string path in new[] { userDir, machineDir })
            {
                try
                {
                    if (!Directory.Exists(path)) continue;
                    Directory.Delete(path, recursive: true);
                    removed.Add(path);
                }
                catch (Exception ex) { errors.Add($"{path}: {ex.Message}"); }
            }
        }

        return new CleanupReport(removed.ToArray(), errors.ToArray(), rebootRecommended);
    }

    private static void DeleteOpenGlassDesktopShortcut()
    {
        foreach (string desktop in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        })
        {
            if (string.IsNullOrWhiteSpace(desktop)) continue;
            string shortcut = Path.Combine(desktop, "Configure OpenGlass.lnk");
            try { if (File.Exists(shortcut)) File.Delete(shortcut); } catch { }
        }
    }

    private static async Task<int> RunProcessAsync(string fileName, string[] args, int timeoutMs)
    {
        var start = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        using var proc = Process.Start(start) ?? throw new IOException($"Could not start {fileName}");
        using var cts = new CancellationTokenSource(timeoutMs);
        await proc.WaitForExitAsync(cts.Token);
        return proc.ExitCode;
    }

    private static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

    public static string BuildPostMsiCleanupScript(
        CleanupSelection selection,
        CleanupInventory inventory,
        string userDataDir,
        string machineDataDir,
        bool interactive,
        string? completionTitle = null,
        string? completionMessage = null,
        string? rebootNote = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Continue'");
        sb.AppendLine("$deadline = (Get-Date).AddSeconds(90)");
        sb.AppendLine("while ((Get-Date) -lt $deadline) {");
        sb.AppendLine("  $mutex = $null");
        sb.AppendLine("  try {");
        sb.AppendLine("    if (-not [System.Threading.Mutex]::TryOpenExisting('Global\\_MSIExecute', [ref]$mutex)) { break }");
        sb.AppendLine("    if ($null -ne $mutex) { $mutex.Dispose() }");
        sb.AppendLine("  } catch { break }");
        sb.AppendLine("  Start-Sleep -Milliseconds 500");
        sb.AppendLine("}");
        sb.AppendLine("Start-Sleep -Seconds 1");
        sb.AppendLine("$rebootNeeded = $false");

        if (selection.RemoveOpenGlass && inventory.OpenGlass?.UninstallerPath is string ogUnins)
        {
            sb.AppendLine("sc.exe config OpenGlassHost start= demand | Out-Null");
            sb.AppendLine("sc.exe stop OpenGlassHost | Out-Null");
            sb.AppendLine("Start-Sleep -Seconds 1");
            sb.AppendLine($"if (Test-Path -LiteralPath {PsQuote(ogUnins)}) {{");
            sb.AppendLine($"  $p = Start-Process -FilePath {PsQuote(ogUnins)} -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait -PassThru");
            sb.AppendLine("  if ($p.ExitCode -eq 3010) { $rebootNeeded = $true }");
            sb.AppendLine("}");
            string pubLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Configure OpenGlass.lnk");
            string usrLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Configure OpenGlass.lnk");
            sb.AppendLine($"Remove-Item -LiteralPath {PsQuote(pubLnk)} -Force -ErrorAction SilentlyContinue");
            sb.AppendLine($"Remove-Item -LiteralPath {PsQuote(usrLnk)} -Force -ErrorAction SilentlyContinue");
        }

        if (selection.RemoveOpenShell && IsValidProductCode(inventory.OpenShell?.ProductCode))
        {
            string startMenu = ThemePreparation.OpenShellExecutable;
            sb.AppendLine($"if (Test-Path -LiteralPath {PsQuote(startMenu)}) {{ Start-Process -FilePath {PsQuote(startMenu)} -ArgumentList '-exit' -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue }}");
            sb.AppendLine("Get-Process -Name 'StartMenu' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue");
            sb.AppendLine($"$p = Start-Process -FilePath 'msiexec.exe' -ArgumentList '/x',{PsQuote(inventory.OpenShell!.ProductCode!)},'/qn','/norestart','REBOOT=ReallySuppress' -Wait -PassThru");
            sb.AppendLine("if ($p.ExitCode -eq 3010) { $rebootNeeded = $true }");
        }

        if (selection.RemoveSecureUxTheme && IsValidProductCode(inventory.SecureUxTheme?.ProductCode))
        {
            sb.AppendLine($"$p = Start-Process -FilePath 'msiexec.exe' -ArgumentList '/x',{PsQuote(inventory.SecureUxTheme!.ProductCode!)},'/qn','/norestart','REBOOT=ReallySuppress' -Wait -PassThru");
            sb.AppendLine("if ($p.ExitCode -eq 0 -or $p.ExitCode -eq 3010) { $rebootNeeded = $true }");
        }

        if (selection.RemoveDownloadedFiles)
        {
            foreach (string path in DownloadedFilePaths(Path.GetFullPath(userDataDir), Path.GetFullPath(machineDataDir)))
                sb.AppendLine($"Remove-Item -LiteralPath {PsQuote(path)} -Recurse -Force -ErrorAction SilentlyContinue");
        }

        if (selection.RemoveAppData)
        {
            sb.AppendLine($"Remove-Item -LiteralPath {PsQuote(Path.GetFullPath(userDataDir))} -Recurse -Force -ErrorAction SilentlyContinue");
            sb.AppendLine($"Remove-Item -LiteralPath {PsQuote(Path.GetFullPath(machineDataDir))} -Recurse -Force -ErrorAction SilentlyContinue");
        }

        if (interactive)
        {
            string title = completionTitle ?? "WinMim";
            string msg = completionMessage ?? "Cleanup finished.";
            string rb = rebootNote ?? "A Windows restart is recommended to finish removing system hooks.";
            sb.AppendLine("Add-Type -AssemblyName System.Windows.Forms");
            sb.AppendLine($"$text = {PsQuote(msg)}");
            sb.AppendLine($"if ($rebootNeeded) {{ $text = $text + \"`r`n`r`n\" + {PsQuote(rb)} }}");
            sb.AppendLine($"[System.Windows.Forms.MessageBox]::Show($text, {PsQuote(title)}, 'OK', 'Information') | Out-Null");
        }

        sb.AppendLine("Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue");
        return sb.ToString();
    }

    public static void SchedulePostMsiCleanup(
        CleanupSelection selection,
        CleanupInventory inventory,
        bool interactive,
        string? userDataDir = null,
        string? machineDataDir = null)
    {
        if (!selection.AnySelected) return;
        string userDir = Path.GetFullPath(userDataDir ?? DefaultUserDataDirectory);
        string machineDir = Path.GetFullPath(machineDataDir ?? DefaultMachineDataDirectory);
        string script = BuildPostMsiCleanupScript(
            selection,
            inventory,
            userDir,
            machineDir,
            interactive,
            UiText.Get("Cleanup.DoneTitle"),
            UiText.Get("Cleanup.DoneMessage"),
            UiText.Get("Cleanup.RebootNote"));
        string scriptPath = Path.Combine(Path.GetTempPath(), $"winmim-cleanup-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        WinMimLog.DualInfo("Cleanup", $"Scheduled post-MSI cleanup script: {scriptPath} (OpenShell={selection.RemoveOpenShell}, SecureUx={selection.RemoveSecureUxTheme}, OpenGlass={selection.RemoveOpenGlass}, Files={selection.RemoveDownloadedFiles}, Data={selection.RemoveAppData})");

        string psExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        var start = new ProcessStartInfo(psExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-WindowStyle");
        start.ArgumentList.Add("Hidden");
        start.ArgumentList.Add("-File");
        start.ArgumentList.Add(scriptPath);
        Process.Start(start)?.Dispose();
    }
}
