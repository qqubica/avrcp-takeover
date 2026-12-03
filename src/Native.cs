using System.Runtime.InteropServices;

namespace AvrcpTakeover;

internal static class Native
{
    [DllImport("kernel32.dll")]
    public static extern bool AttachConsole(int pid);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SetCurrentProcessExplicitAppUserModelID(string id);
}
