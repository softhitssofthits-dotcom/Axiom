using System.Globalization;
using System.Runtime.InteropServices;

namespace Axiom.DesktopHost;

// This short-lived process is launched by the foreground Electron main process.
// Windows decides whether its foreground permission can be delegated; no window
// is activated here and ASFW_ANY is never used.
internal static class ForegroundPermission
{
    public const string Command = "--grant-foreground";

    public static int Run(string[] args)
    {
        if (args.Length != 4 ||
            !nint.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var owner) || owner <= 0 ||
            !uint.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out uint ownerPid) || ownerPid == 0 ||
            !uint.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out uint hostPid) || hostPid == 0 ||
            hostPid == uint.MaxValue || hostPid == ownerPid || hostPid == (uint)Environment.ProcessId)
            return 2;

        if (GetForegroundWindow() != owner || GetWindowThreadProcessId(owner, out uint actualOwnerPid) == 0 || actualOwnerPid != ownerPid)
            return 3;

        return AllowSetForegroundWindow(hostPid) ? 0 : 4;
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
