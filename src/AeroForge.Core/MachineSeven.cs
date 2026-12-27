using Microsoft.Win32;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Diagnostics;

namespace AeroForge.Core;

internal static class OpenGlassDwmDefaults
{
    public static readonly (string Name, int Value, string Description)[] Values =
    [
        ("GlassType", 1, "OpenGlass 3.0.2 Aero glass renderer"),
        ("BlurDeviation", 30, "OpenGlass 3.0.2 blur radius (decodes to 9.0f)"),
        ("RoundRectRadius", 12, "Windows 7 Aero rounded window corners"),
        ("GlassOpacity", 49, "Windows 7 Aero frame opacity"),
        ("CaptionButtons", 2, "Windows 7 Aero caption button geometry"),
        ("TextGlowMode", 1, "Windows 7 Aero title bar text glow"),
        ("ColorizationGlassReflectionIntensity", 15, "Windows 7 Aero glass diagonal reflection"),
        ("ColorizationGlassReflectionParallaxIntensity", 10, "Windows 7 Aero reflection parallax"),
        ("ColorizationOpaqueBlend", 0, "Transparent Aero glass blend"),
        ("GlassOverrideAccent", 1, "Use Windows 7 Aero colorization instead of Windows 10 accent"),
        ("DisableModernBorders", 1, "Disable flat Windows 10 DWM border strokes"),
        ("DisableGlassOnBattery", 0, "Keep Aero glass enabled on battery power"),
        ("ColorizationColorCaption", 0, "Keep classic Aero caption text contrast")
    ];
}

public sealed class MachineOperationTimeoutException(
    string message,
    Exception innerException,
    bool quiescent,
    string[] newReceiptIds) : TimeoutException(message, innerException)
{
    public bool Quiescent { get; } = quiescent;
    public string[] NewReceiptIds { get; } = newReceiptIds;
}

internal interface IElevatedChild : IDisposable
{
    int Id { get; }
    bool HasExited { get; }
    int ExitCode { get; }
    Task WaitForExitAsync(CancellationToken cancellationToken);
    void TryKill();
}

// Separate elevated adapter: the ordinary profile backend still cannot write HKLM.
[SupportedOSPlatform("windows")]
public sealed class MachineSeven
{
    public const string DefaultProfileId = "machine-seven";
    public const string XpProfileId = "machine-xp";
    public const string Explorer=@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer";
    public const string Volume=@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\MTCUVC";
    public const string ShellExplorer=@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer";
    public const string PoliciesExplorer=@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer";
    public const string Dwm=@"HKLM\SOFTWARE\Microsoft\Windows\DWM";

    private static readonly HashSet<string> AllowedOpenGlassNames = new(OpenGlassDwmDefaults.Values.Select(v => v.Name), StringComparer.OrdinalIgnoreCase);

    private readonly IChangeBackend backend;
    private readonly TransactionManager transactions;
    private readonly bool skipGuard;
    private readonly Func<ProcessStartInfo, IElevatedChild>? processStarter;

    internal TimeSpan ElevatedTimeout { get; set; } = TimeSpan.FromMinutes(2);
    internal TimeSpan QuiescenceTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public MachineSeven() : this(null, null, false, null) { }

    internal MachineSeven(string? stateRoot, IChangeBackend? backend, bool skipGuard = false, Func<ProcessStartInfo, IElevatedChild>? processStarter = null)
    {
        this.backend = backend ?? new Backend();
        this.skipGuard = skipGuard;
        this.processStarter = processStarter;
        string root = stateRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinMim", "MachineState");
        transactions = new(this.backend, root);
    }

    public static string ValidateProfileId(string? profileId)
    {
        if (string.IsNullOrEmpty(profileId)) return DefaultProfileId;
        if (profileId is DefaultProfileId or XpProfileId) return profileId;
        throw new ArgumentException("Unsupported machine settings profile: " + profileId, nameof(profileId));
    }

    public static Plan Plan(string profileId = DefaultProfileId)
    {
        string id = ValidateProfileId(profileId);
        var changes = new List<Change>
        {
            new(){Kind=ChangeKind.Registry,Target=Explorer,ValueName="DisableNotificationCenter",ValueKind="DWord",Value="1",Description=UiText.Get("MachineSeven.DisableTheWindows10ActionCenter")},
            new(){Kind=ChangeKind.Registry,Target=Volume,ValueName="EnableMtcUvc",ValueKind="DWord",Value="0",Description=UiText.Get("MachineSeven.ClassicVolumeControl")},
            new(){Kind=ChangeKind.Registry,Target=ShellExplorer,ValueName="HubMode",ValueKind="DWord",Value="1",Description=UiText.Get("MachineSeven.HideQuickAccessWhenFavoritesIsRestored")}
        };
        if (id == DefaultProfileId)
        {
            changes.Add(new() { Kind = ChangeKind.Registry, Target = PoliciesExplorer, ValueName = "HideSCAMeetNow", ValueKind = "DWord", Value = "1", Description = "Hide Windows 10 Meet Now taskbar button" });
            foreach (var (name, value, description) in OpenGlassDwmDefaults.Values)
                changes.Add(new() { Kind = ChangeKind.Registry, Target = Dwm, ValueName = name, ValueKind = "DWord", Value = value.ToString(CultureInfo.InvariantCulture), Description = description });
        }
        return new()
        {
            ProfileId = id,
            ProfileName = id == XpProfileId ? "Системные параметры Windows XP" : UiText.Get("MachineSeven.SevenSystemSettings"),
            Exclusive = true,
            Changes = changes
        };
    }

    private void Guard(bool elevated)
    {
        if (skipGuard) return;
        EnsureLab(elevated);
    }

    private static void EnsureLab(bool elevated)
    {
        var info=WindowsBackend.Inspect();
        if(!info.KnownBase || elevated&&!info.IsAdministrator)throw new InvalidOperationException(UiText.Get("MachineSeven.AnElevatedTokenInTheWindows10"));
    }

    public bool HasRecoveryWork => transactions.History(false).Any(receipt => receipt.Status != "RolledBack");
    public bool HasRecoveryWorkFor(string profileId)
    {
        string id = ValidateProfileId(profileId);
        return transactions.History(false).Any(receipt => receipt.Status != "RolledBack" && receipt.ProfileId == id);
    }

    public HashSet<string> ReceiptIds(string? profileId = null)
    {
        string? id = profileId is null ? null : ValidateProfileId(profileId);
        return transactions.History(false)
            .Where(r => id is null || r.ProfileId == id)
            .Select(r => r.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public Receipt[] NewActiveReceipts(string profileId, IReadOnlySet<string> previousReceiptIds)
    {
        string id = ValidateProfileId(profileId);
        return transactions.History(false)
            .Where(r => r.ProfileId == id && r.Status != "RolledBack" && !previousReceiptIds.Contains(r.Id))
            .ToArray();
    }

    internal bool IsTransactionLockHeld() => transactions.IsLockHeld();

    public Receipt? RollbackReceipt(string receiptId)
    {
        Guard(true);
        if (string.IsNullOrWhiteSpace(receiptId) || !receiptId.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("Invalid machine receipt ID.", nameof(receiptId));
        var receipt = transactions.History(false)
            .FirstOrDefault(r => r.Id.Equals(receiptId, StringComparison.OrdinalIgnoreCase));
        if (receipt is null || receipt.Status == "RolledBack")
            return receipt;
        WinMimLog.Info("MachineSeven", $"Rolling back elevated receipt {receipt.Id} (profile={receipt.ProfileId}, status={receipt.Status}).");
        var result = transactions.Rollback(receipt.FilePath);
        if (!skipGuard && OperatingSystem.IsWindows() && receipt.ProfileId == DefaultProfileId && !HasRecoveryWorkFor(DefaultProfileId))
            StopAndDisableOpenGlassAutoStart();
        return result;
    }

    internal async Task RollbackNewReceiptsElevatedAsync(
        string profileId,
        IReadOnlySet<string> previousReceiptIds,
        Func<string, Task>? elevatedReceiptRollbackRunner = null,
        CancellationToken cancellationToken = default)
    {
        string id = ValidateProfileId(profileId);
        bool lockReleased = await WaitForLockQuiescenceAsync(QuiescenceTimeout, cancellationToken);
        if (!lockReleased)
            throw new IOException("Machine journal lock is still held; skipping rollback to avoid racing a live elevated helper.");

        var newReceipts = NewActiveReceipts(id, previousReceiptIds);
        if (newReceipts.Length == 0)
            return;

        WinMimLog.Warn("MachineSeven", $"Detected {newReceipts.Length} new active receipt(s) for {id} after failed apply: {string.Join(", ", newReceipts.Select(r => $"{r.Id}:{r.Status}"))}");
        foreach (var receipt in newReceipts)
        {
            if (elevatedReceiptRollbackRunner is not null)
            {
                await elevatedReceiptRollbackRunner(receipt.Id);
            }
            else if (skipGuard || (OperatingSystem.IsWindows() && WindowsBackend.Inspect().IsAdministrator))
            {
                var rolled = RollbackReceipt(receipt.Id);
                if (rolled is not null && rolled.Status != "RolledBack")
                    throw new IOException(rolled.Error ?? $"Receipt {receipt.Id} rollback status: {rolled.Status}");
            }
            else
            {
                await ElevatedAsync("machine-seven-restore", id, receiptId: receipt.Id, cancellationToken: cancellationToken);
            }

            var verify = transactions.History(false)
                .FirstOrDefault(r => r.Id.Equals(receipt.Id, StringComparison.OrdinalIgnoreCase));
            if (verify is not null && verify.Status != "RolledBack")
                throw new IOException(verify.Error ?? $"Receipt {receipt.Id} remained in status {verify.Status} after rollback.");
        }
    }

    public Receipt Apply(string profileId = DefaultProfileId)
    {
        Guard(true);
        WinMimLog.Info("MachineSeven", $"Applying elevated profile: {ValidateProfileId(profileId)}");
        return transactions.Apply(Plan(profileId), allowProfileUpdate: true);
    }

    public Receipt? Restore(string? ownerProfileId = null)
    {
        Guard(true);
        WinMimLog.Info("MachineSeven", $"Restoring elevated profile: {ownerProfileId ?? "(all)"}");
        Receipt? result = null;
        if (ownerProfileId is not null)
        {
            string id = ValidateProfileId(ownerProfileId);
            if (!HasRecoveryWorkFor(id)) return null;
            transactions.RollbackOwned(owns: receipt => receipt.ProfileId == id);
            result = transactions.History(false).FirstOrDefault(receipt => receipt.ProfileId == id);
        }
        else
        {
            while (transactions.History(false).FirstOrDefault(r => r.Status != "RolledBack") is { } active)
            {
                result = transactions.Rollback(active.FilePath);
                if (result.Status != "RolledBack") return result;
            }
            if (result is null)
                throw new InvalidOperationException(UiText.Get("MachineSeven.ThereAreNoWinMimSystemSettingsTo"));
        }
        if (!skipGuard && OperatingSystem.IsWindows() && (ownerProfileId is null or DefaultProfileId))
            StopAndDisableOpenGlassAutoStart();
        return result;
    }

    private static void StopAndDisableOpenGlassAutoStart()
    {
        try
        {
            string sc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe");
            if (!File.Exists(sc)) return;

            int queryExit = RunSc(sc, "query", "OpenGlassHost");
            if (queryExit == 1060) // ERROR_SERVICE_DOES_NOT_EXIST
                return;

            int cfgExit = RunSc(sc, "config", "OpenGlassHost", "start=", "demand");
            int stopExit = RunSc(sc, "stop", "OpenGlassHost");
            WinMimLog.Info("MachineSeven", $"OpenGlassHost config/stop exits: config={cfgExit}, stop={stopExit}");

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline && ThemePreparation.OpenGlassProcessRunning())
                Thread.Sleep(200);
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("MachineSeven", "Could not stop/disable OpenGlassHost service during restore.", ex);
        }
    }

    private static int RunSc(string scExe, params string[] arguments)
    {
        var start = new ProcessStartInfo(scExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in arguments)
            start.ArgumentList.Add(arg);
        using var proc = Process.Start(start);
        if (proc is null) return -1;
        proc.WaitForExit(10000);
        return proc.ExitCode;
    }

    public Dictionary<string, ValueState> InspectCurrent(string profileId = DefaultProfileId)
    {
        Guard(false);
        return Plan(profileId).Changes.ToDictionary(c => c.ValueName, c => backend.Read(c));
    }

    public bool IsCurrentConfigured(string? profileId = null)
    {
        string resolvedId = profileId is not null
            ? ValidateProfileId(profileId)
            : (HasRecoveryWorkFor(DefaultProfileId) ? DefaultProfileId : HasRecoveryWorkFor(XpProfileId) ? XpProfileId : DefaultProfileId);
        var current = InspectCurrent(resolvedId);
        return Plan(resolvedId).Changes.All(c => current[c.ValueName].Fingerprint == ValueState.Desired(c).Fingerprint);
    }

    public static Dictionary<string,ValueState> Inspect(string profileId = DefaultProfileId) => new MachineSeven().InspectCurrent(profileId);
    public static bool IsConfigured(string? profileId = null) => new MachineSeven().IsCurrentConfigured(profileId);

    public async Task<bool> EnsureConfiguredAsync(string profileId = DefaultProfileId, Func<string, Task>? elevatedRunner = null, string? xpPackManifest = null, CancellationToken cancellationToken = default)
    {
        string id = ValidateProfileId(profileId);
        Guard(false);
        cancellationToken.ThrowIfCancellationRequested();
        if(transactions.History(false).Any(r=>r.Status is not ("Applied" or "RolledBack")))
            throw new InvalidOperationException(UiText.Get("MachineSeven.AWinMimSystemOperationIsIncompleteRestore"));
        bool needMirror = id == XpProfileId && !string.IsNullOrWhiteSpace(xpPackManifest);
        if(IsCurrentConfigured(id) && !needMirror)return false;
        if (elevatedRunner is not null) await elevatedRunner(id);
        else if (!skipGuard && OperatingSystem.IsWindows() && WindowsBackend.Inspect().IsAdministrator)
        {
            Apply(id);
            if (needMirror) XpSystemThemesMirror.Apply(xpPackManifest!);
        }
        else await ElevatedAsync("machine-seven-apply", id, xpPackManifest, cancellationToken: cancellationToken);
        if(!IsCurrentConfigured(id))throw new IOException(UiText.Get("MachineSeven.SevenSystemSettingsFailedVerification"));
        return true;
    }

    public async Task RestoreElevatedAsync(string? ownerProfileId = null, Func<string?, Task>? elevatedRunner = null)
    {
        string? id = ownerProfileId is null ? null : ValidateProfileId(ownerProfileId);
        bool mirrorPending = id is null or XpProfileId && XpSystemThemesMirror.HasRecoveryWork;
        if (id is not null && !HasRecoveryWorkFor(id) && !mirrorPending) return;
        if (elevatedRunner is not null) { await elevatedRunner(id); return; }
        if (WindowsBackend.Inspect().IsAdministrator)
        {
            if (id is null or XpProfileId)
                XpSystemThemesMirror.Restore();
            if (id is null ? HasRecoveryWork : HasRecoveryWorkFor(id))
            {
                var receipt = Restore(id);
                if (receipt is not null && receipt.Status != "RolledBack")
                    throw new IOException(receipt.Error ?? UiText.Get("MachineSeven.TheSystemAdapterExitedWithCode") + "3");
            }
            return;
        }
        await ElevatedAsync("machine-seven-restore", id);
    }

    private async Task<bool> WaitForLockQuiescenceAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var state = transactions.ProbeLockState();
            if (state == TransactionManager.TransactionLockState.Unlocked)
                return true;
            if (state == TransactionManager.TransactionLockState.Unknown)
                return false;
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(50, cancellationToken);
        }
    }

    private sealed class ProcessElevatedChild(Process process) : IElevatedChild
    {
        public int Id => process.Id;
        public bool HasExited
        {
            get
            {
                try { return process.HasExited; }
                catch (InvalidOperationException) { return true; }
                catch (System.ComponentModel.Win32Exception) { return false; }
            }
        }
        public int ExitCode => process.ExitCode;
        public Task WaitForExitAsync(CancellationToken cancellationToken) => process.WaitForExitAsync(cancellationToken);
        public void TryKill()
        {
            try
            {
                if (!HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
        }
        public void Dispose() => process.Dispose();
    }

    private async Task ElevatedAsync(string operation, string? profileId = null, string? xpPackManifest = null, string? receiptId = null, CancellationToken cancellationToken = default)
    {
        Guard(false);
        cancellationToken.ThrowIfCancellationRequested();
        string cli = processStarter is not null ? "AeroForge.Cli.exe" : (DesktopController.FindHelper()
            ?? throw new FileNotFoundException(UiText.Get("MachineSeven.TheWinMimCLIIsMissingFromThe")));
        var start=new ProcessStartInfo(cli){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
        start.ArgumentList.Add(operation);
        if (!string.IsNullOrEmpty(profileId))
        {
            start.ArgumentList.Add("--profile");
            start.ArgumentList.Add(profileId);
        }
        if (!string.IsNullOrEmpty(xpPackManifest))
        {
            start.ArgumentList.Add("--xp-pack");
            start.ArgumentList.Add(xpPackManifest);
        }
        if (!string.IsNullOrEmpty(receiptId))
        {
            start.ArgumentList.Add("--receipt-id");
            start.ArgumentList.Add(receiptId);
        }
        start.ArgumentList.Add("--accept-experimental");

        var previousIds = profileId is not null
            ? ReceiptIds(profileId)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        WinMimLog.Info("MachineSeven", $"Starting elevated adapter: {operation} (profile={profileId ?? "default"}, receiptId={receiptId ?? "none"}).");
        using var child = processStarter is not null
            ? processStarter(start)
            : new ProcessElevatedChild(Process.Start(start) ?? throw new IOException(UiText.Get("MachineSeven.CouldNotStartTheSystemAdapter")));
        WinMimLog.Info("MachineSeven", $"Elevated adapter {operation} started (PID={child.Id}).");
        try
        {
            await child.WaitForExitAsync(cancellationToken).WaitAsync(ElevatedTimeout, cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            var quiesceDeadline = DateTime.UtcNow + QuiescenceTimeout;
            if (!child.HasExited)
                child.TryKill();
            try
            {
                var remaining = quiesceDeadline - DateTime.UtcNow;
                if (remaining > TimeSpan.Zero && !child.HasExited)
                    await child.WaitForExitAsync(CancellationToken.None).WaitAsync(remaining);
            }
            catch (TimeoutException) { }
            catch (Exception killWaitEx) when (killWaitEx is InvalidOperationException or System.ComponentModel.Win32Exception) { }

            var lockRemaining = quiesceDeadline - DateTime.UtcNow;
            bool lockFree = !transactions.IsLockHeld()
                || (lockRemaining > TimeSpan.Zero && await WaitForLockQuiescenceAsync(lockRemaining, CancellationToken.None));
            bool quiescent = child.HasExited && lockFree;
            string[] newIds = profileId is not null
                ? NewActiveReceipts(profileId, previousIds).Select(r => r.Id).ToArray()
                : [];
            WinMimLog.Warn("MachineSeven",
                $"Elevated adapter {operation} (PID={child.Id}) interrupted ({ex.GetType().Name}); quiescent={quiescent}, exited={child.HasExited}, lockFree={lockFree}, newReceipts=[{string.Join(",", newIds)}].",
                ex);

            if (ex is TimeoutException)
            {
                throw new MachineOperationTimeoutException(
                    $"Elevated adapter '{operation}' timed out after {ElevatedTimeout.TotalSeconds:0.#}s (quiescent={quiescent}, newReceipts={newIds.Length}).",
                    ex, quiescent, newIds);
            }
            if (!quiescent)
            {
                throw new MachineOperationTimeoutException(
                    $"Elevated adapter '{operation}' was cancelled but did not exit cleanly (newReceipts={newIds.Length}).",
                    ex, quiescent: false, newIds);
            }
            throw;
        }
        WinMimLog.Info("MachineSeven", $"Elevated adapter {operation} exited with code {child.ExitCode}.");
        if(child.ExitCode!=0)throw new IOException(transactions.History(false).FirstOrDefault()?.Error??UiText.Get("MachineSeven.TheSystemAdapterExitedWithCode")+child.ExitCode);
    }

    private sealed class Backend:IChangeBackend
    {
        public void Validate(Change c)
        {
            bool allowed=c.Kind==ChangeKind.Registry && (c.Target.Equals(Explorer,StringComparison.OrdinalIgnoreCase)&&c.ValueName=="DisableNotificationCenter"
                || c.Target.Equals(Volume,StringComparison.OrdinalIgnoreCase)&&c.ValueName=="EnableMtcUvc"
                || c.Target.Equals(ShellExplorer,StringComparison.OrdinalIgnoreCase)&&c.ValueName=="HubMode"
                || c.Target.Equals(PoliciesExplorer,StringComparison.OrdinalIgnoreCase)&&c.ValueName=="HideSCAMeetNow"
                || c.Target.Equals(Dwm,StringComparison.OrdinalIgnoreCase)&&AllowedOpenGlassNames.Contains(c.ValueName));
            if(!allowed)throw new InvalidDataException(UiText.Get("MachineSeven.SystemSettingOutsideWinMimSAllowedList"));
        }
        public ValueState Read(Change c)
        {
            Validate(c);
            using var hive=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
            using var key=hive.OpenSubKey(c.Target[5..]);
            if(key==null || !key.GetValueNames().Contains(c.ValueName,StringComparer.OrdinalIgnoreCase))return new();
            var kind=key.GetValueKind(c.ValueName);var value=key.GetValue(c.ValueName,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            string text=kind switch{RegistryValueKind.Binary=>Convert.ToBase64String((byte[])value!),RegistryValueKind.MultiString=>JsonSerializer.Serialize((string[])value!),_=>Convert.ToString(value,CultureInfo.InvariantCulture)??""};
            return new(){Exists=true,Kind=kind.ToString(),Value=text};
        }
        public void Write(Change c,ValueState state)
        {
            EnsureLab(true);Validate(c);
            using var hive=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
            if(!state.Exists){using var existing=hive.OpenSubKey(c.Target[5..],true);existing?.DeleteValue(c.ValueName,false);return;}
            var kind=Enum.Parse<RegistryValueKind>(state.Kind);
            object value=kind switch{RegistryValueKind.DWord=>int.Parse(state.Value!,CultureInfo.InvariantCulture),RegistryValueKind.QWord=>long.Parse(state.Value!,CultureInfo.InvariantCulture),RegistryValueKind.Binary=>Convert.FromBase64String(state.Value!),RegistryValueKind.MultiString=>JsonSerializer.Deserialize<string[]>(state.Value!)!,_=>state.Value??""};
            using var key=hive.CreateSubKey(c.Target[5..],true);key.SetValue(c.ValueName,value,kind);
        }
    }
}
