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

    public MachineSeven() : this(null, null, false) { }

    internal MachineSeven(string? stateRoot, IChangeBackend? backend, bool skipGuard = false)
    {
        this.backend = backend ?? new Backend();
        this.skipGuard = skipGuard;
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

    public async Task<bool> EnsureConfiguredAsync(string profileId = DefaultProfileId, Func<string, Task>? elevatedRunner = null, string? xpPackManifest = null)
    {
        string id = ValidateProfileId(profileId);
        Guard(false);
        if(transactions.History(false).Any(r=>r.Status is not ("Applied" or "RolledBack")))
            throw new InvalidOperationException(UiText.Get("MachineSeven.AWinMimSystemOperationIsIncompleteRestore"));
        bool needMirror = id == XpProfileId && !string.IsNullOrWhiteSpace(xpPackManifest);
        if(IsCurrentConfigured(id) && !needMirror)return false;
        if (elevatedRunner is not null) await elevatedRunner(id);
        else await ElevatedAsync("machine-seven-apply", id, xpPackManifest);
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

    private async Task ElevatedAsync(string operation, string? profileId = null, string? xpPackManifest = null)
    {
        Guard(false);
        string cli=DesktopController.FindHelper()
            ??throw new FileNotFoundException(UiText.Get("MachineSeven.TheWinMimCLIIsMissingFromThe"));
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
        start.ArgumentList.Add("--accept-experimental");
        using var child=Process.Start(start)??throw new IOException(UiText.Get("MachineSeven.CouldNotStartTheSystemAdapter"));
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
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
