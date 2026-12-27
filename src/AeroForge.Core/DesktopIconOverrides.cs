using Microsoft.Win32;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AeroForge.Core;

public static class DesktopIconOverrides
{
    private const uint WmCommand = 0x0111;
    private const uint FcidmShviewRefresh = 0x7103;
    private const uint LvmGetItemCount = 0x1004;
    private const uint SmtoAbortIfHung = 0x0002;
    private static readonly Guid FolderIdRecycleBin = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
    private static readonly Guid FolderIdDesktop = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");

    public static void Refresh() => Refresh(waitForShellView: false);

    public static void Refresh(bool waitForShellView)
    {
        if (OperatingSystem.IsWindows() && waitForShellView)
            WaitForDesktopShellViewReady(TimeSpan.FromSeconds(10));

        void RunPass(string label, TimeSpan? retryTimeout)
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    int rbHr = SHUpdateRecycleBinIcon();
                    WinMimLog.Info("DesktopIconOverrides", $"{label}: SHUpdateRecycleBinIcon() returned 0x{rbHr:X8}.");
                }
                catch (Exception ex)
                {
                    WinMimLog.Warn("DesktopIconOverrides", $"{label}: SHUpdateRecycleBinIcon() failed.", ex);
                }
            }
            // SHCNE_ASSOCCHANGED | SHCNF_FLUSH (0x1000) so desktop/shell icons update immediately without F5.
            SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero);
            if (!OperatingSystem.IsWindows())
                return;
            NotifyKnownFolder(FolderIdRecycleBin, eventId: 0x00002000); // SHCNE_UPDATEITEM
            NotifyKnownFolder(FolderIdDesktop, eventId: 0x00001000);    // SHCNE_UPDATEDIR
            RefreshDesktopShellView(retryTimeout);
        }

        RunPass("Pass1", waitForShellView ? TimeSpan.FromSeconds(10) : null);
        if (OperatingSystem.IsWindows() && waitForShellView)
        {
            // Allow Explorer's async startup icon-cache rebuild to settle, then run a second targeted Recycle Bin refresh.
            Thread.Sleep(1500);
            RunPass("Pass2", TimeSpan.FromSeconds(5));
        }
    }

    public static bool WaitForDesktopShellViewReady(TimeSpan timeout)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        var started = DateTime.UtcNow;
        var deadline = started + timeout;
        while (DateTime.UtcNow < deadline)
        {
            IntPtr defView = FindDesktopShellDefView();
            if (defView != IntPtr.Zero)
            {
                IntPtr listView = FindWindowExW(defView, IntPtr.Zero, "SysListView32", null);
                if (listView != IntPtr.Zero)
                {
                    IntPtr sent = SendMessageTimeoutW(listView, LvmGetItemCount, UIntPtr.Zero, IntPtr.Zero, SmtoAbortIfHung, 500, out UIntPtr count);
                    if (sent != IntPtr.Zero && count != UIntPtr.Zero)
                    {
                        WinMimLog.Info("DesktopIconOverrides", $"Desktop SysListView32 ready after {(DateTime.UtcNow - started).TotalMilliseconds:F0} ms (items={count}).");
                        return true;
                    }
                }
            }
            Thread.Sleep(150);
        }
        WinMimLog.Warn("DesktopIconOverrides", $"WaitForDesktopShellViewReady timed out after {timeout.TotalSeconds:F0}s.");
        return false;
    }

    [SupportedOSPlatform("windows")]
    private static IntPtr FindDesktopShellDefView()
    {
        IntPtr progman = FindWindowW("Progman", null);
        if (progman != IntPtr.Zero)
        {
            IntPtr defView = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
                return defView;
        }
        IntPtr worker = IntPtr.Zero;
        while ((worker = FindWindowExW(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
        {
            IntPtr defView = FindWindowExW(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
                return defView;
        }
        return IntPtr.Zero;
    }

    [SupportedOSPlatform("windows")]
    private static bool TryRefreshViaShellWindows(out int hwndOut)
    {
        hwndOut = 0;
        var shellWindowsClsid = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
        var type = Type.GetTypeFromCLSID(shellWindowsClsid, throwOnError: false);
        if (type is null || Activator.CreateInstance(type) is not IShellWindows shellWindows)
            return false;
        try
        {
            object loc = 0; // CSIDL_DESKTOP
            object empty = Type.Missing;
            const int swcDesktop = 8;
            const int swfoNeedDispatch = 1;
            object? disp = shellWindows.FindWindowSW(ref loc, ref empty, swcDesktop, out int hwnd, swfoNeedDispatch);
            hwndOut = hwnd;
            if (disp is null)
                return false;
            try
            {
                if (disp is not IComServiceProvider sp)
                    return false;
                Guid sidTopLevel = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
                Guid iidShellBrowser = new("000214E2-0000-0000-C000-000000000046");
                int qsHr = sp.QueryService(ref sidTopLevel, ref iidShellBrowser, out object? browserObj);
                if (qsHr < 0 || browserObj is not IShellBrowser browser)
                {
                    WinMimLog.Warn("DesktopIconOverrides", $"QueryService(IShellBrowser) returned 0x{qsHr:X8} (hwnd=0x{hwnd:X}).");
                    return false;
                }
                try
                {
                    int qvHr = browser.QueryActiveShellView(out IShellView? view);
                    if (qvHr < 0 || view is null)
                    {
                        WinMimLog.Warn("DesktopIconOverrides", $"QueryActiveShellView returned 0x{qvHr:X8} (hwnd=0x{hwnd:X}).");
                        return false;
                    }
                    try
                    {
                        int refHr = view.Refresh();
                        WinMimLog.Info("DesktopIconOverrides", $"Desktop IShellView::Refresh() returned 0x{refHr:X8} (hwnd=0x{hwnd:X}).");
                        return refHr == 0;
                    }
                    finally
                    {
                        Marshal.FinalReleaseComObject(view);
                    }
                }
                finally
                {
                    Marshal.FinalReleaseComObject(browser);
                }
            }
            finally
            {
                Marshal.FinalReleaseComObject(disp);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shellWindows);
        }
    }

    public static void RefreshDesktopShellView(TimeSpan? retryTimeout = null)
    {
        if (!OperatingSystem.IsWindows())
            return;
        bool refreshed = false;
        int attempts = 0;
        var thread = new Thread(() =>
        {
            var deadline = retryTimeout.HasValue ? DateTime.UtcNow + retryTimeout.Value : DateTime.UtcNow;
            do
            {
                attempts++;
                try
                {
                    if (TryRefreshViaShellWindows(out int hwnd))
                    {
                        refreshed = true;
                        WinMimLog.Info("DesktopIconOverrides", $"RefreshDesktopShellView succeeded on attempt {attempts} (hwnd=0x{hwnd:X}).");
                        return;
                    }
                }
                catch (Exception ex)
                {
                    WinMimLog.Warn("DesktopIconOverrides", $"RefreshDesktopShellView attempt {attempts} failed.", ex);
                }
                if (!retryTimeout.HasValue || DateTime.UtcNow >= deadline)
                    break;
                Thread.Sleep(250);
            }
            while (true);

            WinMimLog.Warn("DesktopIconOverrides", $"IShellWindows::FindWindowSW(SWC_DESKTOP) did not succeed after {attempts} attempt(s).");
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join((retryTimeout ?? TimeSpan.Zero) + TimeSpan.FromSeconds(3));

        if (!refreshed)
        {
            IntPtr defView = FindDesktopShellDefView();
            if (defView != IntPtr.Zero)
            {
                IntPtr sent = SendMessageTimeoutW(defView, WmCommand, new UIntPtr(FcidmShviewRefresh), IntPtr.Zero, SmtoAbortIfHung, 1000, out _);
                WinMimLog.Info("DesktopIconOverrides", $"Fallback SHELLDLL_DefView WM_COMMAND(FCIDM_SHVIEW_REFRESH) hwnd=0x{defView:X} ok={sent != IntPtr.Zero}.");
            }
            else
            {
                WinMimLog.Warn("DesktopIconOverrides", "Fallback SHELLDLL_DefView lookup returned null.");
            }
        }
    }

    private static void NotifyKnownFolder(Guid folderId, uint eventId)
    {
        try
        {
            int hr = SHGetKnownFolderIDList(ref folderId, 0, IntPtr.Zero, out IntPtr pidl);
            if (hr == 0 && pidl != IntPtr.Zero)
            {
                try { SHChangeNotify(eventId, 0x1000, pidl, IntPtr.Zero); } // SHCNF_IDLIST (0) | SHCNF_FLUSH (0x1000)
                finally { CoTaskMemFree(pidl); }
            }
            else
            {
                WinMimLog.Warn("DesktopIconOverrides", $"SHGetKnownFolderIDList({folderId}) returned 0x{hr:X8}.");
            }
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("DesktopIconOverrides", $"NotifyKnownFolder({folderId}) failed.", ex);
        }
    }
    private static readonly string[] Classes=["Folder","Directory","Drive",
        @"CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
        @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}",
        @"CLSID\{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}",
        @"CLSID\{26EE0668-A00A-44D7-9371-BEB064C98683}",
        @"CLSID\{21EC2020-3AEA-1069-A2DD-08002B30309D}",
        @"CLSID\{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}",
        @"CLSID\{031E4825-7B94-4DC3-B131-E946B44C8DD5}",
        @"CLSID\{59031A47-3F72-44A7-89C5-5595FE6B30EE}",
        @"CLSID\{323CA680-C24D-4099-B94D-446DD2D7249E}",
        @"CLSID\{7007ACC7-3202-11D1-AAD2-00805FC1270E}",
        @"CLSID\{B4FB3F98-C1EA-428D-A78A-D1F5659CBA93}"];
    public static bool Allows(Change change)=>change.Kind==ChangeKind.Registry
        && Classes.Any(c=>change.Target.Equals(@"HKCU\Software\Classes\"+c+@"\DefaultIcon",StringComparison.OrdinalIgnoreCase)
            || c.StartsWith(@"CLSID\",StringComparison.Ordinal) && change.Target.Equals(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\"+c+@"\DefaultIcon",StringComparison.OrdinalIgnoreCase))
        && change.ValueName is "" or "empty" or "full";
    public static Change[] Build(string directory,Func<string,string,string?>? read=null)
    {
        PrivateIconPack.Settings(directory); // Validate every external resource before recording a path.
        var pack=JsonFile.Read<PrivateIconPack>(SafePath.Under(directory,"manifest.json"));
        var resources=pack.Files.ToDictionary(f=>f.FileName,StringComparer.OrdinalIgnoreCase);
        read??=ReadClassIcon;
        var result=new List<Change>();
        foreach(string item in Classes)
            foreach(string name in new[]{"","empty","full"})
            {
                string? original=read(item+@"\DefaultIcon",name);
                if(string.IsNullOrWhiteSpace(original))continue;
                int comma=original.LastIndexOf(',');
                if(comma<0 || !int.TryParse(original[(comma+1)..],NumberStyles.Integer,CultureInfo.InvariantCulture,out int index))continue;
                string source=Environment.ExpandEnvironmentVariables(original[..comma].Trim().Trim('"'));
                string file=Path.GetFileName(source);
                if(!resources.TryGetValue(file,out var resource))continue;
                if(index>=0)
                {
                    // Positive indices depend on resource ordering; persist the actual group ID.
                    uint count=PrivateExtractIconsW(source,index,32,32,out IntPtr icon,out uint resourceId,1,0);
                    if(icon!=IntPtr.Zero)DestroyIcon(icon);
                    if(count!=1 || resourceId==uint.MaxValue || resourceId>int.MaxValue)continue;
                    index=-(int)resourceId;
                }
                result.Add(new(){Kind=ChangeKind.Registry,Target=@"HKCU\Software\Classes\"+item+@"\DefaultIcon",ValueName=name,ValueKind="String",
                    Value=SafePath.Under(directory,resource.FileName)+","+index.ToString(CultureInfo.InvariantCulture),Description="Значок Windows 7: "+item+" "+name});
                if(item.StartsWith(@"CLSID\",StringComparison.Ordinal))
                    result.Add(new(){Kind=ChangeKind.Registry,Target=@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\"+item+@"\DefaultIcon",ValueName=name,ValueKind="String",
                        Value=SafePath.Under(directory,resource.FileName)+","+index.ToString(CultureInfo.InvariantCulture),Description="Значок рабочего стола Windows 7: "+item+" "+name});
            }
        return result.ToArray();
    }
    [SupportedOSPlatform("windows")]
    private static string? ReadClassIcon(string path,string name)
    {using var key=Registry.ClassesRoot.OpenSubKey(path);return key?.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern uint PrivateExtractIconsW(string file,int index,int width,int height,out IntPtr icon,out uint resourceId,uint count,uint flags);
    [DllImport("user32.dll")]private static extern bool DestroyIcon(IntPtr icon);
    [ComImport]
    [Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }
        object Item(object index);
        object _NewEnum();
        void Register(object pid, int hwnd, int swClass, out int plCookie);
        void RegisterPending(int lThreadId, ref object pvarloc, ref object pvarlocRoot, int swClass, out int plCookie);
        void Revoke(int lCookie);
        void OnNavigate(int lCookie, ref object pvarloc);
        void OnActivated(int lCookie, bool fActive);
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object? FindWindowSW(ref object pvarLoc, ref object pvarLocRoot, int swClass, out int pHWND, int swfwOptions);
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IComServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppvObject);
    }

    [ComImport]
    [Guid("000214E2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr phwnd);
        [PreserveSig] int ContextSensitiveHelp(int fEnterMode);
        [PreserveSig] int InsertMenusSB(IntPtr hmenuShared, IntPtr lpMenuWidths);
        [PreserveSig] int SetMenuSB(IntPtr hmenuShared, IntPtr holemenuRes, IntPtr hwndActiveObject);
        [PreserveSig] int RemoveMenusSB(IntPtr hmenuShared);
        [PreserveSig] int SetStatusTextSB(IntPtr pszStatusText);
        [PreserveSig] int EnableModelessSB(int fEnable);
        [PreserveSig] int TranslateAcceleratorSB(IntPtr pmsg, ushort wID);
        [PreserveSig] int BrowseObject(IntPtr pidl, uint wFlags);
        [PreserveSig] int GetViewStateStream(uint grfMode, out IntPtr ppStrm);
        [PreserveSig] int GetControlWindow(uint id, out IntPtr phwnd);
        [PreserveSig] int SendControlMsg(uint id, uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr pret);
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out IShellView? ppshv);
    }

    [ComImport]
    [Guid("000214E3-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        [PreserveSig] int GetWindow(out IntPtr phwnd);
        [PreserveSig] int ContextSensitiveHelp(int fEnterMode);
        [PreserveSig] int TranslateAccelerator(IntPtr pmsg);
        [PreserveSig] int EnableModeless(int fEnable);
        [PreserveSig] int UIActivate(uint uState);
        [PreserveSig] int Refresh();
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr FindWindowW(string? lpClassName,string? lpWindowName);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr FindWindowExW(IntPtr hWndParent,IntPtr hWndChildAfter,string? lpszClass,string? lpszWindow);
    [DllImport("user32.dll",SetLastError=true)]private static extern IntPtr SendMessageTimeoutW(IntPtr hWnd,uint msg,UIntPtr wParam,IntPtr lParam,uint fuFlags,uint uTimeout,out UIntPtr lpdwResult);
    [DllImport("shell32.dll")]private static extern void SHChangeNotify(uint eventId,uint flags,IntPtr first,IntPtr second);
    [DllImport("shell32.dll")]private static extern int SHUpdateRecycleBinIcon();
    [DllImport("shell32.dll")]private static extern int SHGetKnownFolderIDList(ref Guid rfid,uint dwFlags,IntPtr hToken,out IntPtr ppidl);
    [DllImport("ole32.dll")]private static extern void CoTaskMemFree(IntPtr ptr);
}
