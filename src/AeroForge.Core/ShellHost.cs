using System.Diagnostics;
using System.Runtime.Versioning;
using System.Runtime.InteropServices;
using System.Text;

namespace AeroForge.Core;

[SupportedOSPlatform("windows")]
public sealed class ShellHost(string hostRoot, Catalog catalog)
{
    private readonly string root = Path.GetFullPath(hostRoot);
    public string Executable => SafePath.Under(root, "windhawk.exe");
    public sealed record ModuleState(int ProcessId,string ModuleId,string Status,int ManagerId=0,long SessionCreated=0);
    public ModuleState[] ExplorerStates()
    {
        string directory=SafePath.Under(root,"Data/Engine/ModsWritable/mod-status");
        if(!Directory.Exists(directory))return [];
        var result=new List<ModuleState>();
        foreach(string file in Directory.EnumerateFiles(directory))
        {
            var parts=Path.GetFileName(file).Split('_',4);
            if(parts.Length!=4 || !int.TryParse(parts[2],out int processId) || !int.TryParse(parts[0],out int managerId) || !long.TryParse(parts[1],out long sessionCreated))continue;
            try
            {
                using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                using var reader=new StreamReader(stream,Encoding.Unicode);
                var value=reader.ReadToEnd().Split('|',2);
                if(value.Length==2 && value[0].Equals("explorer.exe",StringComparison.OrdinalIgnoreCase))
                    result.Add(new(processId,parts[3],value[1],managerId,sessionCreated));
            }
            catch(IOException) { } // Metadata disappears when its owning process exits.
        }
        return result.ToArray();
    }
    public async Task WaitForExplorerAsync(TimeSpan timeout,CancellationToken cancellationToken=default)
    {
        var profile=JsonFile.Read<ActiveProfile>(SafePath.Under(root,"active-profile.json"));
        var expected=catalog.Modules.Where(m=>profile.Modules.Contains(m.Id)
            && m.Includes.Any(i=>i=="*"||i.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase))
            && !m.Excludes.Any(i=>i.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase))).ToArray();
        var deadline=DateTime.UtcNow+timeout;
        string[] pending=[];
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            GetWindowThreadProcessId(FindWindowW("Shell_TrayWnd",null),out uint processId);
            var loaded=ExplorerStates().Where(s=>s.ProcessId==processId&&ManagedSession(s.ManagerId))
                .GroupBy(s=>s.ModuleId).ToDictionary(g=>g.Key,g=>g.OrderByDescending(s=>s.SessionCreated).First().Status);
            pending=expected.Where(m=>!loaded.TryGetValue(m.ManagedId,out string? status)||status!="Loaded").Select(m=>m.Id).ToArray();
            if(processId!=0 && pending.Length==0){WinMimLog.Info("ShellHost",$"Explorer PID={processId} ready with all {expected.Length} modules.");await Task.Delay(250,cancellationToken);return;}
            await Task.Delay(250,cancellationToken);
        }while(DateTime.UtcNow<deadline);
        WinMimLog.Error("ShellHost", $"WaitForExplorerAsync timed out; pending modules: {string.Join(", ", pending)}");
        throw new TimeoutException(UiText.Get("ShellHost.ExplorerIsNotReadyTheseModulesAre")+string.Join(", ",pending));
    }
    private bool ManagedSession(int id)
    {
        try
        {
            string? path=WindowsProcessInfo.ImagePath(id);
            return string.Equals(path,Executable,StringComparison.OrdinalIgnoreCase)
                || string.Equals(path,SafePath.Under(root,"windhawk-x64-helper.exe"),StringComparison.OrdinalIgnoreCase);
        }
        catch(System.ComponentModel.Win32Exception){return false;}
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr FindWindowW(string className,string? windowName);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
    public bool IsRunning()
    {
        foreach (var p in Process.GetProcessesByName("windhawk"))
        {
            using (p)
                try { if (string.Equals(WindowsProcessInfo.ImagePath(p.Id), Executable, StringComparison.OrdinalIgnoreCase)) return true; }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
        }
        return false;
    }
    public void EnsureStopped()
    { if (IsRunning()) throw new InvalidOperationException(UiText.Get("ShellHost.StopTheProfileFirstSoItsModules")); }
    public void Start()
    {
        var info = WindowsBackend.Inspect();
        if (!info.KnownBase) throw new InvalidOperationException(UiText.Get("ShellHost.ThisBuildIsIntendedForWindows10"));
        if (info.IsAdministrator) throw new InvalidOperationException(UiText.Get("ShellHost.RunAeroForgeWithoutAdministratorRightsTheEngine"));
        if (IsRunning()) return;
        new WindowsBackend(root).CleanupRetiredModules();
        if (Process.GetProcessesByName("windhawk").Length > 0)
            throw new InvalidOperationException(UiText.Get("ShellHost.AnotherWindhawkInstanceIsRunningStopIt"));
        var profile = JsonFile.Read<ActiveProfile>(SafePath.Under(root, "active-profile.json"));
        foreach (var file in catalog.RuntimeFiles.Concat(catalog.Modules.Where(m => profile.Modules.Contains(m.Id)).SelectMany(m => m.Binaries)))
        {
            string path = SafePath.Under(root, file.Target);
            if (!File.Exists(path))
                throw new FileNotFoundException(UiText.Get("ShellHost.EngineFileMissing") + file.Target, path);
            if (!Hashing.File(path).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.Get("ShellHost.EngineFileChanged") + file.Target);
        }
        if(profile.Modules.Contains("win7-display-control-panel-restorer"))
        {
            // Upstream can remove this disposable cache when unloading.
            string cache=SafePath.Under(root,ExternalDisplayProvider.Target);
            if(File.Exists(cache))ExternalDisplayProvider.Read(cache);
            else
            {
                if(string.IsNullOrEmpty(profile.DisplayProvider))throw new FileNotFoundException(UiText.Get("ShellHost.ApplyAProfileWithAnExternalDisplay"));
                var resource=new Change{Kind=ChangeKind.File,Target=ExternalDisplayProvider.Target,Content=ExternalDisplayProvider.Read(profile.DisplayProvider)};
                new WindowsBackend(root).Write(resource,ValueState.Desired(resource));
            }
        }
        // The persistent GUI host must not inherit a CLI caller's redirected pipes:
        // otherwise PowerShell waits for EOF until Windhawk itself exits.
        var start = new ProcessStartInfo(Executable) { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-tray-only");
        WinMimLog.Info("ShellHost", $"Starting Windhawk host: {Executable} -tray-only (profile={profile.Profile})");
        var child = Process.Start(start);
        if(child!=null)
        {
            child.BeginOutputReadLine(); child.BeginErrorReadLine();
            child.Exited+=(_,_)=>child.Dispose();
            child.EnableRaisingEvents=true;
        }
    }
    private bool IsHelperRunning()
    {
        string helper = SafePath.Under(root, "windhawk-x64-helper.exe");
        foreach (var p in Process.GetProcessesByName("windhawk-x64-helper"))
        {
            using (p)
                try { if (string.Equals(WindowsProcessInfo.ImagePath(p.Id), helper, StringComparison.OrdinalIgnoreCase)) return true; }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
        }
        return false;
    }
    public async Task StopAsync()
    {
        if (!IsRunning() && !IsHelperRunning()) { new WindowsBackend(root).CleanupRetiredModules(); return; }
        if (IsRunning())
        {
            var start = new ProcessStartInfo(Executable) { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("-exit");
            using var p = Process.Start(start);
            if (p != null) await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        }
        for (int i = 0; i < 60 && (IsRunning() || IsHelperRunning()); i++)
        {
            if (i >= 12 && !IsRunning() && IsHelperRunning())
            {
                string helper = SafePath.Under(root, "windhawk-x64-helper.exe");
                foreach (var proc in Process.GetProcessesByName("windhawk-x64-helper"))
                {
                    using (proc)
                        try
                        {
                            if (string.Equals(WindowsProcessInfo.ImagePath(proc.Id), helper, StringComparison.OrdinalIgnoreCase))
                                proc.Kill();
                        }
                        catch (System.ComponentModel.Win32Exception) { }
                        catch (InvalidOperationException) { }
                }
            }
            await Task.Delay(250);
        }
        if (IsRunning()) throw new IOException(UiText.Get("ShellHost.TheEngineIsStillRunningExitFrom"));
        WinMimLog.Info("ShellHost", "Windhawk host stopped.");
        // Give injected processes a brief settle window to finish unloading windhawk.dll / *.whl.
        await Task.Delay(400);
        new WindowsBackend(root).CleanupRetiredModules();
    }
    public Task StopDesktopAsync()=>WithDesktopStoppedAsync(StopAsync);
    public Task WithDesktopStoppedAsync(Func<Task> action, Func<Task>? afterTransition = null, bool allowElevated = false)
    {
        DesktopController.EnsureLab(allowElevated);
        return RunWithExplorerStoppedAsync(action, afterTransition);
    }
    internal Task WithXpDesktopStoppedAsync(Func<Task> action, Func<Task>? afterTransition = null, bool recovering = false, bool allowElevated = false)
    {
        XpCompatibility.Require(recovering, allowElevated);
        return RunWithExplorerStoppedAsync(action, afterTransition);
    }
    private static async Task RunWithExplorerStoppedAsync(Func<Task> action, Func<Task>? afterTransition)
    {
        // Some upstream Explorer modules leave a window subclass behind when
        // unloaded (notably Aero Tray's Customize link). End the owned lab
        // Explorer processes before unloading their DLLs. Keep Windows' shell
        // auto-restart from racing unload AND visual-style rollback, then
        // bring the desktop back at its final state. This is a transition,
        // not a persistent process/window polling service.
        using var finished = new CancellationTokenSource();
        Task monitor = Task.CompletedTask;
        try
        {
            try
            {
                DesktopController.StopOwnedExplorer();
                monitor = Task.Run(async () =>
                {
                    while (true)
                    {
                        await Task.Delay(100, finished.Token);
                        finished.Token.ThrowIfCancellationRequested();
                        try { DesktopController.StopOwnedExplorer(); }
                        catch (Exception ex) { WinMimLog.Warn("ShellHost", "Transient error stopping Explorer during transition.", ex); }
                    }
                });
                await action();
            }
            finally
            {
                finished.Cancel();
                try { await monitor; }
                catch (OperationCanceledException) when (finished.IsCancellationRequested) { }
            }

            // The engine can attach to a newly started shell. Finish stopping
            // transient Explorer processes before allowing that to happen.
            if (afterTransition != null) await afterTransition();
        }
        finally
        {
            await DesktopController.EnsureExplorerStartedAsync();
        }
    }
    private sealed class ActiveProfile
    { public string Profile { get; set; } = ""; public string[] Modules { get; set; } = []; public string? DisplayProvider { get; set; } }
}
