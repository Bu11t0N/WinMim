using Microsoft.Win32;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Diagnostics;

namespace AeroForge.Core;

// Separate elevated adapter: the ordinary profile backend still cannot write HKLM.
[SupportedOSPlatform("windows")]
public sealed class MachineSeven
{
    public const string DefaultProfileId = "machine-seven";
    public const string XpProfileId = "machine-xp";
    public const string Explorer=@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer";
    public const string Volume=@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\MTCUVC";
    public const string ShellExplorer=@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer";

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
        return new()
        {
            ProfileId = id,
            ProfileName = id == XpProfileId ? "Системные параметры Windows XP" : UiText.Get("MachineSeven.SevenSystemSettings"),
            Exclusive = true,
            Changes =
            [
                new(){Kind=ChangeKind.Registry,Target=Explorer,ValueName="DisableNotificationCenter",ValueKind="DWord",Value="1",Description=UiText.Get("MachineSeven.DisableTheWindows10ActionCenter")},
                new(){Kind=ChangeKind.Registry,Target=Volume,ValueName="EnableMtcUvc",ValueKind="DWord",Value="0",Description=UiText.Get("MachineSeven.ClassicVolumeControl")},
                new(){Kind=ChangeKind.Registry,Target=ShellExplorer,ValueName="HubMode",ValueKind="DWord",Value="1",Description=UiText.Get("MachineSeven.HideQuickAccessWhenFavoritesIsRestored")}
            ]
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
        return transactions.Apply(Plan(profileId), allowProfileUpdate: true);
    }

    public Receipt? Restore(string? ownerProfileId = null)
    {
        Guard(true);
        if (ownerProfileId is not null)
        {
            string id = ValidateProfileId(ownerProfileId);
            if (!HasRecoveryWorkFor(id)) return null;
            transactions.RollbackOwned(owns: receipt => receipt.ProfileId == id);
            return transactions.History(false).FirstOrDefault(receipt => receipt.ProfileId == id);
        }
        Receipt? result=null;
        while(transactions.History(false).FirstOrDefault(r=>r.Status!="RolledBack") is {} active)
        {
            result=transactions.Rollback(active.FilePath);
            if(result.Status!="RolledBack")return result;
        }
        return result??throw new InvalidOperationException(UiText.Get("MachineSeven.ThereAreNoWinMimSystemSettingsTo"));
    }

    public Dictionary<string, ValueState> InspectCurrent()
    {
        Guard(false);
        return Plan().Changes.ToDictionary(c => c.ValueName, c => backend.Read(c));
    }

    public bool IsCurrentConfigured()
    {
        var current = InspectCurrent();
        return Plan().Changes.All(c => current[c.ValueName].Fingerprint == ValueState.Desired(c).Fingerprint);
    }

    public static Dictionary<string,ValueState> Inspect() => new MachineSeven().InspectCurrent();
    public static bool IsConfigured() => new MachineSeven().IsCurrentConfigured();

    public async Task<bool> EnsureConfiguredAsync(string profileId = DefaultProfileId, Func<string, Task>? elevatedRunner = null, string? xpPackManifest = null)
    {
        string id = ValidateProfileId(profileId);
        Guard(false);
        if(transactions.History(false).Any(r=>r.Status is not ("Applied" or "RolledBack")))
            throw new InvalidOperationException(UiText.Get("MachineSeven.AWinMimSystemOperationIsIncompleteRestore"));
        bool needMirror = id == XpProfileId && !string.IsNullOrWhiteSpace(xpPackManifest);
        if(IsCurrentConfigured() && !needMirror)return false;
        if (elevatedRunner is not null) await elevatedRunner(id);
        else await ElevatedAsync("machine-seven-apply", id, xpPackManifest);
        if(!IsCurrentConfigured())throw new IOException(UiText.Get("MachineSeven.SevenSystemSettingsFailedVerification"));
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
                || c.Target.Equals(ShellExplorer,StringComparison.OrdinalIgnoreCase)&&c.ValueName=="HubMode");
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
