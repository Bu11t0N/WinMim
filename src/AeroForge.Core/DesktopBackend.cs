using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace AeroForge.Core;

public interface IRollbackFallbackBackend
{
    ValueState ResolveRollbackState(Change change, ValueState recordedBefore);
}

internal readonly record struct LanguageBarOptionState(bool Legacy, bool LegacySwitch);

internal interface ILanguageBarOperations
{
    LanguageBarOptionState Read();
    void Write(bool legacy);
}

[SupportedOSPlatform("windows")]
public sealed class DesktopBackend : IChangeBackend, IRollbackFallbackBackend
{
    private readonly bool preserveStyleMetrics;
    private readonly ILanguageBarOperations languageBar;
    private readonly WindowsBackend filesAndRegistry;

    public DesktopBackend(string root, bool preserveStyleMetrics = false)
        : this(root, preserveStyleMetrics, new NativeLanguageBarOperations())
    {
    }

    internal DesktopBackend(string root, bool preserveStyleMetrics, ILanguageBarOperations languageBar)
    {
        this.preserveStyleMetrics = preserveStyleMetrics;
        this.languageBar = languageBar;
        filesAndRegistry = new(root, allowDesktopSettings: true);
    }

    public ValueState ResolveRollbackState(Change change, ValueState recordedBefore)
    {
        if (change.Kind == ChangeKind.Wallpaper
            && recordedBefore.Exists
            && !string.IsNullOrEmpty(recordedBefore.Value)
            && !File.Exists(recordedBefore.Value))
        {
            string stock = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Web\Wallpaper\Windows\img0.jpg");
            string fallback = File.Exists(stock) ? Path.GetFullPath(stock).ToUpperInvariant() : "";
            return new ValueState { Exists = true, Kind = "Wallpaper", Value = fallback };
        }
        if (change.Kind == ChangeKind.VisualStyle)
        {
            bool needsFallback = !recordedBefore.Exists || string.IsNullOrWhiteSpace(recordedBefore.Value);
            if (!needsFallback)
            {
                try
                {
                    var style = VisualStyleState.Decode(recordedBefore.Value!);
                    needsFallback = !File.Exists(style.Path);
                }
                catch { needsFallback = true; }
            }
            if (needsFallback)
            {
                string aero = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Resources\Themes\Aero\aero.msstyles");
                if (File.Exists(aero))
                    return new ValueState { Exists = true, Kind = "VisualStyle", Value = new VisualStyleState(aero, "NormalColor", "NormalSize").Encode() };
            }
        }
        return recordedBefore;
    }
    public void Validate(Change change)
    {
        switch (change.Kind)
        {
            case ChangeKind.ClassicAppearance:
            case ChangeKind.XpAppearance:
                if(change.Target!="Windows.ClassicAppearance")throw new InvalidDataException("Invalid Classic appearance target");
                if(change.Value!=null)_=ClassicAppearance.Parse(change.Value);
                break;
            case ChangeKind.RegistryKey:
                if(change.Target!=DesktopRegistryPolicy.FavoritesNamespace || change.ValueName!="" || change.ValueKind!="RegistryKey" || change.Value is not (null or "present"))
                    throw new InvalidDataException("Only the owned Favorites namespace key can be registered");
                break;
            case ChangeKind.File: filesAndRegistry.Validate(change); break;
            case ChangeKind.Registry:
                if (!DesktopRegistryPolicy.Allows(change)) throw new InvalidDataException("Setting is outside the desktop profile: " + change.Target + "\\" + change.ValueName);
                filesAndRegistry.Validate(change); break;
            case ChangeKind.VisualStyle:
                if (change.Target != "Windows.VisualStyle") throw new InvalidDataException("Invalid visual style target");
                if (change.Value != null) ValidateStyle(VisualStyleState.Decode(change.Value));
                break;
            case ChangeKind.Wallpaper:
                if (change.Target != "Windows.Wallpaper") throw new InvalidDataException("Invalid wallpaper target");
                if (!string.IsNullOrEmpty(change.Value) && !Path.IsPathFullyQualified(change.Value)) throw new InvalidDataException("Wallpaper needs an absolute path");
                break;
            case ChangeKind.TaskbarState:
                if(change.Target!="Windows.TaskbarState" || change.Value!=null && (!uint.TryParse(change.Value,out uint bits) || bits>1))
                    throw new InvalidDataException("Invalid taskbar state");
                break;
            case ChangeKind.LanguageBar:
                if(change.Target!="Windows.LanguageBar")throw new InvalidDataException("Invalid language bar target");
                if(change.Value!=null)_=LanguageBarState.Decode(change.Value);
                break;
            default: throw new InvalidDataException("Unsupported desktop change");
        }
    }
    private static void ValidateStyle(VisualStyleState style)
    {
        if (!Path.IsPathFullyQualified(style.Path) || !style.Path.EndsWith(".msstyles", StringComparison.OrdinalIgnoreCase)
            || style.Path.IndexOfAny(['\0','\r','\n']) >= 0 || style.Color.IndexOfAny(['\0','\r','\n']) >= 0 || style.Size.IndexOfAny(['\0','\r','\n']) >= 0)
            throw new InvalidDataException("Invalid visual style state");
    }
    public ValueState Read(Change change)
    {
        Validate(change);
        if(change.Kind is ChangeKind.ClassicAppearance or ChangeKind.XpAppearance)return new(){Exists=true,Kind="ClassicAppearance",Value=ClassicAppearance.Serialize(change.Kind==ChangeKind.XpAppearance?XpAppearance.ReadPhysical():ClassicAppearance.Read())};
        if(change.Kind==ChangeKind.RegistryKey)
        {
            using var key=Registry.CurrentUser.OpenSubKey(change.Target[5..]);
            return new(){Exists=key!=null,Kind="RegistryKey",Value=key!=null?"present":null};
        }
        if(change.Kind==ChangeKind.TaskbarState)
        {
            IntPtr tray=FindWindowW("Shell_TrayWnd",null);
            if(tray!=IntPtr.Zero)
            {
                var data=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>(),Window=tray};
                uint live=(uint)(SHAppBarMessage(4,ref data).ToUInt64()&1);
                return new(){Exists=true,Kind="TaskbarState",Value=live.ToString(System.Globalization.CultureInfo.InvariantCulture)};
            }
            if(TryReadStuckRectsAutoHide(out uint persisted))
                return new(){Exists=true,Kind="TaskbarState",Value=persisted.ToString(System.Globalization.CultureInfo.InvariantCulture)};
            var fallbackData=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>()};
            return new(){Exists=true,Kind="TaskbarState",Value=(SHAppBarMessage(4,ref fallbackData).ToUInt64()&1).ToString(System.Globalization.CultureInfo.InvariantCulture)};
        }
        if (change.Kind == ChangeKind.VisualStyle)
        {
            if(preserveStyleMetrics)RefreshProcessThemeCache();
            var path = new StringBuilder(32768); var color = new StringBuilder(256); var size = new StringBuilder(256);
            int hr = GetCurrentThemeName(path, path.Capacity, color, color.Capacity, size, size.Capacity);
            // 0x80070490 (ERROR_NOT_FOUND / E_PROP_ID_UNSUPPORTED) means no visual style is currently active.
            // Return an absent state instead of throwing so rollback can cleanly restore the original style.
            if (hr == unchecked((int)0x80070490))
                return new() { Exists = false, Kind = "VisualStyle", Value = "" };
            Marshal.ThrowExceptionForHR(hr);
            return new() { Exists=true,Kind="VisualStyle",Value=new VisualStyleState(path.ToString(),color.ToString(),size.ToString()).Encode() };
        }
        if (change.Kind == ChangeKind.Wallpaper)
        {
            var path = new StringBuilder(32768);
            if (!GetWallpaper(0x73,(uint)path.Capacity,path,0)) throw new Win32Exception();
            return new() { Exists=true,Kind="Wallpaper",Value=path.Length==0 ? "" : Path.GetFullPath(path.ToString()).ToUpperInvariant() };
        }
        if (change.Kind == ChangeKind.LanguageBar)
            return new() { Exists = true, Kind = "LanguageBar", Value = ReadLanguageBarState().Encode() };
        return filesAndRegistry.Read(change);
    }
    public void Write(Change change, ValueState state)
    {
        Validate(change);
        if(change.Kind is ChangeKind.ClassicAppearance or ChangeKind.XpAppearance)
        {
            if(!state.Exists||state.Kind!="ClassicAppearance")throw new InvalidDataException("Invalid Classic snapshot");
            var appearance=ClassicAppearance.Parse(state.Value!);
            if(change.Kind==ChangeKind.XpAppearance)XpAppearance.WritePhysical(appearance);else ClassicAppearance.Write(appearance);return;
        }
        if(change.Kind==ChangeKind.RegistryKey)
        {
            if(state.Exists)
            {
                if(state.Kind!="RegistryKey" || state.Value!="present")throw new InvalidDataException("Invalid namespace key snapshot");
                using var created=Registry.CurrentUser.CreateSubKey(change.Target[5..],true);
            }
            else
            {
                using(var existing=Registry.CurrentUser.OpenSubKey(change.Target[5..]))
                    if(existing!=null && (existing.ValueCount!=0 || existing.SubKeyCount!=0))
                        throw new IOException("Namespace key contains later changes; it was preserved.");
                Registry.CurrentUser.DeleteSubKey(change.Target[5..],false);
            }
            return;
        }
        if(change.Kind==ChangeKind.TaskbarState)
        {
            if(!state.Exists || state.Kind!="TaskbarState" || !uint.TryParse(state.Value,out uint bits) || bits>1)throw new InvalidDataException("Invalid taskbar snapshot");
            IntPtr tray=FindWindowW("Shell_TrayWnd",null);
            bool persisted=PersistStuckRectsAutoHide(bits);
            if(tray!=IntPtr.Zero)
            {
                var data=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>(),Window=tray};
                // Only own ABS_AUTOHIDE. Modern Windows does not retain ABS_ALWAYSONTOP.
                ulong previous=SHAppBarMessage(4,ref data).ToUInt64();
                data.Parameter=new IntPtr((long)((previous&~1UL)|bits));
                SHAppBarMessage(10,ref data);
            }
            else if(!persisted)
            {
                throw new InvalidOperationException("Панель задач не найдена.");
            }
            return;
        }
        if (change.Kind == ChangeKind.VisualStyle)
        {
            if (!state.Exists || state.Kind != "VisualStyle") throw new InvalidDataException("Invalid style snapshot");
            var style=VisualStyleState.Decode(state.Value!);ValidateStyle(style);
            if (!File.Exists(style.Path)) throw new FileNotFoundException("Визуальный стиль отсутствует",style.Path);
            // UxTheme resets this DWM preference even when reapplying the same style.
            // Keep the side effect inside the logical style operation so reverse-order
            // rollback and repeat application retain the independently journalled value.
            var colorization=new Change { Kind=ChangeKind.Registry,Target=DesktopRegistryPolicy.Dwm,ValueName="EnableWindowColorization" };
            var beforeColorization=filesAndRegistry.Read(colorization);
            var beforeAppearance=preserveStyleMetrics?XpAppearance.ReadPhysical():null;
            int InvokeSetStyle()
            {
                try { return SetSystemVisualStyle(style.Path, style.Color, style.Size, 0); }
                finally
                {
                    filesAndRegistry.Write(colorization, beforeColorization);
                    // XP journals metrics/colors separately. A style operation must
                    // not reset restored user metrics while unwinding that journal.
                    if (beforeAppearance != null) XpAppearance.WritePhysical(beforeAppearance);
                }
            }
            int result = InvokeSetStyle();
            if (result < 0) throw new InvalidOperationException($"Windows отклонила визуальный стиль (0x{result:X8}). Проверьте установленный SecureUxTheme и перезагрузите Windows.");
            if (preserveStyleMetrics)
            {
                string? observed = Read(change).Value;
                bool matched = observed == state.Value;
                for (int attempt = 0; !matched && attempt < 10; attempt++)
                {
                    if (attempt == 5)
                    {
                        WinMimLog.Warn("DesktopBackend", $"Visual style still mismatched after 1s (expected={state.Value}, observed={observed}); retrying SetSystemVisualStyle.");
                        int retryResult = InvokeSetStyle();
                        if (retryResult < 0)
                            throw new InvalidOperationException($"Windows отклонила визуальный стиль (0x{retryResult:X8}). Проверьте установленный SecureUxTheme и перезагрузите Windows.");
                    }
                    Thread.Sleep(200);
                    observed = Read(change).Value;
                    matched = observed == state.Value;
                }
                if (!matched)
                    throw new IOException("Windows не сохранила выбранный стиль. Ожидалось: " + state.Value + "; получено: " + observed);
            }
            return;
        }
        if (change.Kind == ChangeKind.Wallpaper)
        {
            if (!state.Exists || state.Kind != "Wallpaper" || state.Value == null) throw new InvalidDataException("Invalid wallpaper snapshot");
            if (state.Value.Length>0 && !File.Exists(state.Value)) throw new FileNotFoundException("Файл обоев отсутствует",state.Value);
            if (!SetWallpaper(0x14,0,state.Value,3)) throw new Win32Exception();
            return;
        }
        if (change.Kind == ChangeKind.LanguageBar)
        {
            if (!state.Exists || state.Kind != "LanguageBar" || state.Value == null) throw new InvalidDataException("Invalid language bar snapshot");
            WriteLanguageBarState(LanguageBarState.Decode(state.Value));
            return;
        }
        filesAndRegistry.Write(change,state);
    }
    private const string LangBarSubKey = @"Software\Microsoft\CTF\LangBar";
    internal sealed record LanguageBarState(bool Legacy)
    {
        public string Encode() => System.Text.Json.JsonSerializer.Serialize(new { legacy = Legacy });
        public static LanguageBarState Decode(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != System.Text.Json.JsonValueKind.Object
                    || !root.TryGetProperty("legacy", out var leg)
                    || leg.ValueKind is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False))
                    throw new InvalidDataException("Invalid language bar state: missing boolean 'legacy'.");
                return new(leg.GetBoolean());
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new InvalidDataException("Invalid language bar state JSON.", ex);
            }
        }
    }

    internal static (int ExitCode, string StdOut, string StdErr) RunProcessBounded(System.Diagnostics.ProcessStartInfo psi, int timeoutMs)
    {
        using var proc = System.Diagnostics.Process.Start(psi)
            ?? throw new IOException($"Failed to start process '{psi.FileName}'.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            try { proc.WaitForExit(2000); } catch { }
            throw new IOException($"Process '{psi.FileName}' timed out after {timeoutMs} ms.",
                new TimeoutException($"Process '{psi.FileName}' exceeded {timeoutMs} ms."));
        }
        if (!Task.WhenAll(stdoutTask, stderrTask).Wait(2000))
            throw new IOException($"Process '{psi.FileName}' exited but its output streams remained open.",
                new TimeoutException($"Output drain timed out after exit."));
        return (proc.ExitCode, stdoutTask.Result, stderrTask.Result);
    }

    internal sealed class NativeLanguageBarOperations : ILanguageBarOperations
    {
        private const uint SpiGetThreadLocalInputSettings = 0x104E;
        private const uint SpiGetSystemLanguageBar = 0x1050;
        private const uint SpiSetSystemLanguageBar = 0x1051;
        private const uint SpifUpdateIniFileAndSendChange = 0x0003;

        private readonly Func<uint, (bool Ok, int Value, int Error)> queryInt;
        private readonly Func<uint, int, (bool Ok, int Error)> setInt;

        public NativeLanguageBarOperations()
            : this(DefaultQueryInt, DefaultSetInt)
        {
        }

        internal NativeLanguageBarOperations(
            Func<uint, (bool Ok, int Value, int Error)> queryInt,
            Func<uint, int, (bool Ok, int Error)> setInt)
        {
            this.queryInt = queryInt;
            this.setInt = setInt;
        }

        private static (bool Ok, int Value, int Error) DefaultQueryInt(uint action)
        {
            bool ok = SystemParametersInfoGetInt(action, 0, out int value, 0);
            return (ok, value, ok ? 0 : Marshal.GetLastWin32Error());
        }

        private static (bool Ok, int Error) DefaultSetInt(uint action, int value)
        {
            bool ok = SystemParametersInfoSetInt(action, 0, new IntPtr(value), SpifUpdateIniFileAndSendChange);
            return (ok, ok ? 0 : Marshal.GetLastWin32Error());
        }

        public LanguageBarOptionState Read()
        {
            var bar = queryInt(SpiGetSystemLanguageBar);
            if (!bar.Ok)
                throw new IOException($"SystemParametersInfoW(SPI_GETSYSTEMLANGUAGEBAR) failed (error {bar.Error}).",
                    new Win32Exception(bar.Error));
            var sw = queryInt(SpiGetThreadLocalInputSettings);
            if (!sw.Ok)
                throw new IOException($"SystemParametersInfoW(SPI_GETTHREADLOCALINPUTSETTINGS) failed (error {sw.Error}).",
                    new Win32Exception(sw.Error));
            return new LanguageBarOptionState(bar.Value != 0, sw.Value != 0);
        }

        public void Write(bool legacy)
        {
            // Verify live state before changing anything so IsLegacySwitchingMode is never guessed or altered.
            var before = Read();
            var set = setInt(SpiSetSystemLanguageBar, legacy ? 1 : 0);
            if (!set.Ok)
                throw new IOException($"SystemParametersInfoW(SPI_SETSYSTEMLANGUAGEBAR) failed (error {set.Error}).",
                    new Win32Exception(set.Error));
            var after = Read();
            if (after.Legacy != legacy || after.LegacySwitch != before.LegacySwitch)
                throw new IOException($"Language bar state verification failed (expected legacy={legacy}, switch={before.LegacySwitch}; observed legacy={after.Legacy}, switch={after.LegacySwitch}).");
        }
    }

    private LanguageBarState ReadLanguageBarState()
    {
        var live = languageBar.Read();
        return new(live.Legacy);
    }

    private void WriteLanguageBarState(LanguageBarState desired)
    {
        languageBar.Write(desired.Legacy);
    }
    private const string StuckRects3SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3";
    internal static bool TryReadStuckRectsAutoHide(out uint bit)
    {
        bit = 0;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StuckRects3SubKey, false);
            if (key?.GetValue("Settings") is byte[] bytes && bytes.Length >= 9)
            {
                bit = (uint)(bytes[8] & 1);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            WinMimLog.Warn("DesktopBackend", "Could not read StuckRects3 taskbar auto-hide state.", ex);
        }
        return false;
    }
    internal static bool PersistStuckRectsAutoHide(uint bit)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StuckRects3SubKey, true);
            if (key?.GetValue("Settings") is byte[] bytes && bytes.Length >= 9)
            {
                byte updated = (byte)((bytes[8] & ~1) | ((int)bit & 1));
                if (bytes[8] != updated)
                {
                    bytes[8] = updated;
                    key.SetValue("Settings", bytes, RegistryValueKind.Binary);
                }
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            WinMimLog.Warn("DesktopBackend", "Could not persist StuckRects3 taskbar auto-hide state.", ex);
        }
        return false;
    }
    public static bool SyncLiveTaskbarAutoHide(bool autoHide)
    {
        uint desired = autoHide ? 1u : 0u;
        bool persisted = PersistStuckRectsAutoHide(desired);
        IntPtr tray = FindWindowW("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero)
            return persisted;
        var data = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>(), Window = tray };
        ulong current = SHAppBarMessage(4, ref data).ToUInt64();
        if ((current & 1UL) != desired)
        {
            data.Parameter = new IntPtr((long)((current & ~1UL) | desired));
            SHAppBarMessage(10, ref data);
            WinMimLog.Info("DesktopBackend", $"Synced live taskbar auto-hide state from {current & 1UL} to {desired}.");
        }
        return true;
    }
    private static int CountInstalledKeyboardLayouts()
    {
        int liveCount = GetKeyboardLayoutList(0, null);
        int preloadCount = 0;
        try
        {
            using var preload = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Preload", false);
            if (preload is not null)
                preloadCount = preload.GetValueNames().Count(n => int.TryParse(n, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _));
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("DesktopBackend", "Could not read HKCU\\Keyboard Layout\\Preload.", ex);
        }
        return Math.Max(liveCount, preloadCount);
    }

    public static void SyncLiveLegacyLanguageBar()
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            int layoutCount = CountInstalledKeyboardLayouts();
            if (layoutCount < 2)
            {
                WinMimLog.Info("DesktopBackend", $"Skipping legacy Language Bar docking because OS reports only {layoutCount} keyboard layout(s).");
                return;
            }
            bool startedCtfmon = EnsureCtfmonRunning();
            if (startedCtfmon)
                Thread.Sleep(300);

            bool showLabel = true;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(LangBarSubKey, false);
                if (key?.GetValue("Label") is int lbl)
                    showLabel = lbl != 0;
            }
            catch { }

            const uint TfSftDeskband = 0x00000800u;
            const uint TfSftLabels = 0x00000080u;
            const uint TfSftNoLabels = 0x00000100u;
            const uint TfSftNoExtraIconsOnMinimized = 0x00000400u;

            var thread = new Thread(() =>
            {
                try
                {
                    var langBarMgrClsid = new Guid("EBB08C45-6C4A-4FDC-AE53-4EB8C4C7DB8E");
                    var mgrType = Type.GetTypeFromCLSID(langBarMgrClsid, throwOnError: false);
                    if (mgrType is not null && Activator.CreateInstance(mgrType) is ITfLangBarMgr mgr)
                    {
                        try
                        {
                            uint desiredFlags = TfSftDeskband | (showLabel ? TfSftLabels : TfSftNoLabels) | TfSftNoExtraIconsOnMinimized;
                            int hr = mgr.ShowFloating(desiredFlags);
                            if (hr < 0)
                                hr = mgr.ShowFloating(TfSftDeskband);
                            int statusHr = mgr.GetShowFloatingStatus(out uint actualFlags);
                            WinMimLog.Info("DesktopBackend", $"ITfLangBarMgr::ShowFloating(TF_SFT_DESKBAND=0x{desiredFlags:X}) returned 0x{hr:X8}, status=0x{statusHr:X8} flags=0x{actualFlags:X} (layouts={layoutCount}, label={showLabel}).");
                        }
                        finally
                        {
                            Marshal.FinalReleaseComObject(mgr);
                        }
                    }
                }
                catch (Exception ex)
                {
                    WinMimLog.Warn("DesktopBackend", "Could not dock live legacy Language Bar via ITfLangBarMgr.", ex);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            thread.Join(TimeSpan.FromSeconds(4));
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("DesktopBackend", "SyncLiveLegacyLanguageBar failed.", ex);
        }
    }

    private static bool EnsureCtfmonRunning()
    {
        try
        {
            int sessionId = System.Diagnostics.Process.GetCurrentProcess().SessionId;
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("ctfmon"))
            {
                using (proc)
                {
                    try { if (proc.SessionId == sessionId && !proc.HasExited) return false; }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }
            string ctfmon = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ctfmon.exe");
            if (File.Exists(ctfmon))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ctfmon) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
                return true;
            }
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("DesktopBackend", "Could not ensure ctfmon.exe is running.", ex);
        }
        return false;
    }

    [ComImport]
    [Guid("87955690-E627-11D2-8DDB-00105A2799B5")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITfLangBarMgr
    {
        [PreserveSig] int AdviseEventSink([MarshalAs(UnmanagedType.IUnknown)] object pSink, IntPtr hwnd, uint dwFlags, out uint pdwCookie);
        [PreserveSig] int UnadviseEventSink(uint dwCookie);
        [PreserveSig] int GetThreadMarshalInterface(uint dwThreadId, uint dwType, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);
        [PreserveSig] int GetThreadLangBarItemMgr(uint dwThreadId, [MarshalAs(UnmanagedType.IUnknown)] out object pplbi, out uint pdwThreadid);
        [PreserveSig] int GetInputProcessorProfiles(uint dwThreadId, [MarshalAs(UnmanagedType.IUnknown)] out object ppaip, out uint pdwThreadid);
        [PreserveSig] int RestoreLastFocus(out uint pdwThreadId, int fPrev);
        [PreserveSig] int SetModalInput(IntPtr pSink, uint dwThreadId, uint dwFlags);
        [PreserveSig] int ShowFloating(uint dwFlags);
        [PreserveSig] int GetShowFloatingStatus(out uint pdwFlags);
    }

    public static void NotifySettingsChanged()
    {
        // Broadcast application configuration changes; no mouse/keyboard automation.
        SendMessageTimeout(new IntPtr(0xFFFF),0x1A,UIntPtr.Zero,"ImmersiveColorSet",2,1000,out _);
        SendMessageTimeout(new IntPtr(0xFFFF),0x1A,UIntPtr.Zero,"TraySettings",2,1000,out _);
        SendMessageTimeout(new IntPtr(0xFFFF),0x31A,UIntPtr.Zero,null,2,1000,out _);
        SendMessageTimeout(new IntPtr(0xFFFF),0x320,UIntPtr.Zero,null,2,1000,out _);
    }
    private static void RefreshProcessThemeCache()
    {
        // A CLI/worker without a window never receives WM_THEMECHANGED. UxTheme
        // can then report the old process-local theme after a successful #65.
        // Let a stock window process that notification synchronously before
        // reading state; no permanent window, message loop or helper process.
        IntPtr window=CreateWindowExW(0,"STATIC","",0,0,0,0,0,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(window==IntPtr.Zero)throw new Win32Exception();
        try{SendMessageW(window,0x031A,IntPtr.Zero,IntPtr.Zero);}
        finally{DestroyWindow(window);}
    }
    [DllImport("user32.dll",ExactSpelling=true)]private static extern int GetKeyboardLayoutList(int nBuff,IntPtr[]? lpList);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern IntPtr CreateWindowExW(uint exStyle,string className,string title,uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr parameter);
    [DllImport("user32.dll")]private static extern IntPtr SendMessageW(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")]private static extern bool DestroyWindow(IntPtr window);
    [StructLayout(LayoutKind.Sequential)] private struct AppBarData
    { public uint Size; public IntPtr Window; public uint Callback; public uint Edge; public int Left,Top,Right,Bottom; public IntPtr Parameter; }
    [DllImport("shell32.dll",ExactSpelling=true)] private static extern UIntPtr SHAppBarMessage(uint message,ref AppBarData data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern IntPtr FindWindowW(string className,string? title);
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern int GetCurrentThemeName(StringBuilder path,int pathLength,StringBuilder color,int colorLength,StringBuilder size,int sizeLength);
    // Undocumented Windows export; deliberately restricted to the tested lab by DesktopController.
    [DllImport("uxtheme.dll",EntryPoint="#65",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern int SetSystemVisualStyle(string path,string color,string size,uint reserved);
    [DllImport("user32.dll",EntryPoint="SystemParametersInfoW",CharSet=CharSet.Unicode,SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetWallpaper(uint action,uint parameter,StringBuilder path,uint flags);
    [DllImport("user32.dll",EntryPoint="SystemParametersInfoW",CharSet=CharSet.Unicode,SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SetWallpaper(uint action,uint parameter,string path,uint flags);
    [DllImport("user32.dll",EntryPoint="SystemParametersInfoW",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SystemParametersInfoGetInt(uint action,uint parameter,out int value,uint flags);
    [DllImport("user32.dll",EntryPoint="SystemParametersInfoW",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SystemParametersInfoSetInt(uint action,uint parameter,IntPtr value,uint flags);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window,uint message,UIntPtr wParam,string? lParam,uint flags,uint timeout,out UIntPtr result);
}
