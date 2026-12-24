using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace AeroForge.Core;

public static class WinMimLog
{
    private const long MaxFileBytes = 5L * 1024 * 1024;
    private const int MaxFilesPerDirectory = 20;
    private static readonly TimeSpan RetentionPeriod = TimeSpan.FromDays(14);
    private static readonly object SyncLock = new();

    private static string _channel = "winmim";
    private static string? _directoryOverride;
    private static bool _preferMachineDir;
    private static DateTime _lastPruneDate = DateTime.MinValue;

    public static string UserDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AeroForge", "Logs");

    public static string MachineDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "WinMim", "Logs");

    public static string InstallerMirrorDirectory => Path.Combine(UserDirectory, "Installer");

    public static string SystemMirrorDirectory => Path.Combine(UserDirectory, "System");

    public static string ActiveDirectory
    {
        get
        {
            lock (SyncLock)
            {
                return ResolveDirectory();
            }
        }
    }

    private static string ResolveDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_directoryOverride))
            return _directoryOverride!;
        return _preferMachineDir ? MachineDirectory : UserDirectory;
    }

    public static void Configure(string channel = "winmim", bool preferMachineDir = false, string? directoryOverride = null)
    {
        lock (SyncLock)
        {
            _channel = string.IsNullOrWhiteSpace(channel) ? "winmim" : SanitizeToken(channel);
            _preferMachineDir = preferMachineDir;
            _directoryOverride = string.IsNullOrWhiteSpace(directoryOverride) ? null : Path.GetFullPath(directoryOverride);
            _lastPruneDate = DateTime.MinValue;
        }
    }

    public static void Info(string component, string message) => Write("INFO", component, message, null, dualWrite: false);

    public static void Warn(string component, string message, Exception? exception = null) => Write("WARN", component, message, exception, dualWrite: false);

    public static void Error(string component, string message, Exception? exception = null) => Write("ERROR", component, message, exception, dualWrite: false);

    public static void DualInfo(string component, string message) => Write("INFO", component, message, null, dualWrite: true);

    public static void DualError(string component, string message, Exception? exception = null) => Write("ERROR", component, message, exception, dualWrite: true);

    public static void LogSessionStart(string role, string[] args)
    {
        try
        {
            string version = typeof(WinMimLog).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            string osInfo = OperatingSystem.IsWindows() ? SafeInspectHostSummary() : RuntimeInformation.OSDescription;
            string argText = args.Length == 0 ? "(none)" : string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
            int pid = Environment.ProcessId;
            int sessionId = 0;
            try { using var p = Process.GetCurrentProcess(); sessionId = p.SessionId; } catch { }
            Info(role, $"=== Session start | WinMim {version} | PID={pid} | Session={sessionId} | .NET={Environment.Version} | {RuntimeInformation.ProcessArchitecture} | Lang={UiText.Language} | OS={osInfo} | Args={argText} ===");
        }
        catch { }
    }

    private static string SafeInspectHostSummary()
    {
        try
        {
            var info = WindowsBackend.Inspect();
            return $"{info.Os} build {info.Build}.{info.Revision} ({info.Architecture}) Admin={info.IsAdministrator}";
        }
        catch (Exception ex)
        {
            return $"{RuntimeInformation.OSDescription} (inspect failed: {ex.Message})";
        }
    }

    public static string FormatExceptionDetails(Exception exception)
    {
        var sb = new StringBuilder();
        AppendException(sb, exception, 0);
        return sb.ToString();
    }

    private static void AppendException(StringBuilder sb, Exception ex, int depth)
    {
        string indent = new(' ', depth * 2);
        sb.Append(indent)
          .Append(depth == 0 ? "Exception: " : "InnerException: ")
          .Append(ex.GetType().FullName)
          .Append($" (HResult=0x{ex.HResult:X8})");
        if (ex is HttpRequestException hre)
        {
            sb.Append($" [HttpRequestError={hre.HttpRequestError}");
            if (hre.StatusCode.HasValue)
                sb.Append($", StatusCode={(int)hre.StatusCode.Value} {hre.StatusCode.Value}");
            sb.Append(']');
        }
        if (ex is SocketException se)
            sb.Append($" [SocketErrorCode={se.SocketErrorCode} ({(int)se.SocketErrorCode})]");
        if (ex is Win32Exception w32)
            sb.Append($" [NativeErrorCode={w32.NativeErrorCode}]");
        sb.Append(": ").AppendLine(ex.Message);
        if (!string.IsNullOrWhiteSpace(ex.StackTrace))
        {
            foreach (string line in ex.StackTrace.Split('\n'))
                sb.Append(indent).Append("  ").AppendLine(line.TrimEnd('\r'));
        }
        if (ex is AggregateException agg)
        {
            foreach (var inner in agg.InnerExceptions)
                AppendException(sb, inner, depth + 1);
        }
        else if (ex.InnerException is not null)
        {
            AppendException(sb, ex.InnerException, depth + 1);
        }
    }

    private static void Write(string level, string component, string message, Exception? exception, bool dualWrite)
    {
        try
        {
            var now = DateTime.Now;
            string comp = string.IsNullOrWhiteSpace(component) ? "Core" : component.Trim();
            var sb = new StringBuilder();
            sb.Append($"{now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{comp}] [P{Environment.ProcessId}/T{Environment.CurrentManagedThreadId}] {message}");
            sb.AppendLine();
            if (exception is not null)
                sb.Append(FormatExceptionDetails(exception));
            string payload = sb.ToString();

            lock (SyncLock)
            {
                string primary = ResolveDirectory();
                WriteToDirectory(primary, _channel, now, payload);
                if (dualWrite)
                {
                    string secondary = string.Equals(Path.GetFullPath(primary), Path.GetFullPath(MachineDirectory), StringComparison.OrdinalIgnoreCase)
                        ? UserDirectory
                        : MachineDirectory;
                    WriteToDirectory(secondary, _channel, now, payload);
                }
            }
        }
        catch { }
    }

    private static void WriteToDirectory(string directory, string channel, DateTime now, string payload)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string basePath = Path.Combine(directory, $"{channel}-{now:yyyy-MM-dd}.log");
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            string target = RotateIfNeeded(directory, channel, now, basePath, bytes.Length);
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    using var stream = new FileStream(target, FileMode.Append, FileAccess.Write, FileShare.Read);
                    stream.Write(bytes, 0, bytes.Length);
                    break;
                }
                catch (IOException) when (attempt < 9)
                {
                    Thread.Sleep(25);
                }
            }
            if (_lastPruneDate.Date != now.Date)
            {
                _lastPruneDate = now.Date;
                PruneDirectory(directory, now);
            }
        }
        catch { }
    }

    private static string RotateIfNeeded(string directory, string channel, DateTime now, string basePath, int incomingBytes)
    {
        try
        {
            if (!File.Exists(basePath))
                return basePath;
            long currentSize = new FileInfo(basePath).Length;
            if (currentSize + incomingBytes <= MaxFileBytes)
                return basePath;
            string prefix = $"{channel}-{now:yyyy-MM-dd}";
            for (int index = 1; index < 1000; index++)
            {
                string rotated = Path.Combine(directory, $"{prefix}.{index}.log");
                if (!File.Exists(rotated))
                {
                    File.Move(basePath, rotated);
                    break;
                }
            }
        }
        catch { }
        return basePath;
    }

    private static void PruneDirectory(string directory, DateTime now)
    {
        try
        {
            var files = Directory.EnumerateFiles(directory, "*.log")
                .Select(path => new FileInfo(path))
                .OrderByDescending(info => info.LastWriteTimeUtc)
                .ToList();
            DateTime cutoff = now.ToUniversalTime() - RetentionPeriod;
            for (int i = 0; i < files.Count; i++)
            {
                if (i >= MaxFilesPerDirectory || files[i].LastWriteTimeUtc < cutoff)
                {
                    try { files[i].Delete(); } catch { }
                }
            }
        }
        catch { }
    }

    public static int MirrorRecentInstallerLogs(string? tempDirectory = null, string? mirrorDirectory = null)
    {
        return MirrorLogPattern(tempDirectory ?? Path.GetTempPath(), mirrorDirectory ?? InstallerMirrorDirectory, "WinMim-Setup*.log");
    }

    public static int MirrorRecentMachineLogs(string? machineDirectory = null, string? mirrorDirectory = null)
    {
        return MirrorLogPattern(machineDirectory ?? MachineDirectory, mirrorDirectory ?? SystemMirrorDirectory, "cli-*.log");
    }

    private static int MirrorLogPattern(string sourceDir, string destDir, string pattern)
    {
        int copied = 0;
        try
        {
            if (!Directory.Exists(sourceDir)) return 0;
            DateTime cutoff = DateTime.UtcNow.AddDays(-7);
            const long maxLogBytes = 4L * 1024 * 1024;
            foreach (string file in Directory.EnumerateFiles(sourceDir, pattern))
            {
                try
                {
                    var info = new FileInfo(file);
                    if (!info.Exists || info.Length == 0 || info.Length > maxLogBytes || info.LastWriteTimeUtc < cutoff)
                        continue;
                    Directory.CreateDirectory(destDir);
                    string target = Path.Combine(destDir, info.Name);
                    if (File.Exists(target))
                    {
                        var targetInfo = new FileInfo(target);
                        if (targetInfo.LastWriteTimeUtc >= info.LastWriteTimeUtc && targetInfo.Length == info.Length)
                            continue;
                    }
                    using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read);
                    src.CopyTo(dst);
                    File.SetLastWriteTimeUtc(target, info.LastWriteTimeUtc);
                    copied++;
                }
                catch { }
            }
        }
        catch { }
        return copied;
    }

    public static string[] ReadRecentTail(int maxLines = 80, string? directory = null)
    {
        try
        {
            string dir = directory ?? ActiveDirectory;
            if (!Directory.Exists(dir)) return [];
            var latest = Directory.EnumerateFiles(dir, "*.log")
                .Select(path => new FileInfo(path))
                .OrderByDescending(info => info.LastWriteTimeUtc)
                .FirstOrDefault();
            if (latest is null) return [];
            using var stream = new FileStream(latest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var lines = new Queue<string>(Math.Max(1, maxLines));
            while (reader.ReadLine() is { } line)
            {
                if (lines.Count >= maxLines)
                    lines.Dequeue();
                lines.Enqueue(line);
            }
            return lines.ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static string SanitizeToken(string value)
    {
        var chars = value.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        return chars.Length == 0 ? "winmim" : new string(chars);
    }
}
