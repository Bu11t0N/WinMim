using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AeroForge.Core;

[SupportedOSPlatform("windows")]
internal static class XpCompatibility
{
    // Windows 10 x64 Vibranium/2004-22H2/LTSC 2021 servicing range (19041-19045).
    // Aligned with native SupportsWin10Frames() in winmim-classic-frames.wh.cpp.
    internal const int MinBuild = 19041;
    internal const int MaxBuild = 19045;

    internal static bool SupportsBuild(int build) => build is >= MinBuild and <= MaxBuild;

    internal static void Require(bool recovering = false, bool allowElevated = false)
    {
        var info = WindowsBackend.Inspect();
        int session = ClassicSession.ActiveSession;
        if (info.IsAdministrator && !(recovering && allowElevated))
            throw new InvalidOperationException(UiText.Get("DesktopController.RunWinMimInAStandardSessionWithout"));
        if (session < 1 || Process.GetCurrentProcess().SessionId != session)
            throw new InvalidOperationException(UiText.Get("Classic95Setup.SignInToTheActiveLocalWindows"));
        if (RuntimeInformation.OSArchitecture != Architecture.X64 || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            !SupportsBuild(info.Build))
            throw new InvalidOperationException(UiText.Format("XpCompatibility.OS", info.Architecture, info.Build, info.Revision));
        if (recovering) return;
        Version runtime = Environment.Version;
        string desktop = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..",
            "Microsoft.WindowsDesktop.App", $"{runtime.Major}.{runtime.Minor}.{runtime.Build}"));
        if (runtime.Major < 10 || !File.Exists(Path.Combine(desktop, "PresentationFramework.dll")))
            throw new InvalidOperationException(UiText.Format("XpCompatibility.Runtime", runtime));
    }
}
