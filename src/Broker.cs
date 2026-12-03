using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace AvrcpTakeover;

/// <summary>
/// The only part that runs as SYSTEM. It does three things for the agent of one user:
/// it stops or starts the Windows service BthAvctpSvc, it opens the AVRCP transport driver with
/// the identity of that service, and it gives the open handle to the agent.
/// It accepts only device paths of the AVRCP transport interface.
/// </summary>
public static unsafe class Broker
{
    public const string PipeName = "avrcp-takeover-broker";
    const string ServiceName = "BthAvctpSvc";
    // The SID of the service BthAvctpSvc. The driver's security descriptor names exactly this SID.
    const string ServiceSid = "S-1-5-80-1264790548-4164306546-4160824920-750804445-3452039388";
    static readonly Regex AllowedPath = new(@"^\\\\\?\\BTHENUM#\{0000110[ce]-0000-1000-8000-00805f9b34fb\}[^\\]*#\{bc03ba80-efb5-4149-9cdd-0d1074a940e1\}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static IntPtr _token; // impersonation token that holds the service SID

    public static int Run(string userSid)
    {
        Log.Write($"broker start, user {userSid}");
        try { Process.EnterDebugMode(); } catch (Exception e) { Log.Write("EnterDebugMode: " + e.Message); }
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(userSid), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        while (true)
        {
            try
            {
                using var pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 4096, 4096, security);
                pipe.WaitForConnection();
                using var reader = new StreamReader(pipe, leaveOpen: true);
                using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    string reply;
                    try { reply = Handle(line, pipe); }
                    catch (Exception e) { reply = "ERR " + e.GetType().Name + ": " + e.Message; }
                    if (!line.StartsWith("STATUS")) Log.Write($"{line} -> {reply}");
                    writer.WriteLine(reply);
                }
            }
            catch (IOException) { }
            catch (Exception e) { Log.Write("pipe: " + e); Thread.Sleep(1000); }
        }
    }

    static string Handle(string line, NamedPipeServerStream pipe)
    {
        var parts = line.Split(' ', 2);
        string arg = parts.Length > 1 ? parts[1] : "";
        switch (parts[0])
        {
            case "STATUS":
                return $"OK svc={ServiceState(out _)} token={(_token != IntPtr.Zero ? 1 : 0)}";
            case "STOPSVC":
                return StopService();
            case "STARTSVC":
                return StartService();
            case "PREPARE":
            {
                // Proves that the identity opens the driver. It changes nothing: the Windows service keeps its own handle.
                if (!AllowedPath.IsMatch(arg)) return "ERR path not allowed";
                string t = EnsureToken();
                if (t != "") return "ERR " + t;
                using var h = OpenAsService(arg, out int error);
                return h.IsInvalid ? $"ERR open failed, error {error}" : "OK";
            }
            case "TAKEOVER":
            case "OPEN":
            {
                if (!AllowedPath.IsMatch(arg)) return "ERR path not allowed";
                string t = EnsureToken();
                if (t != "") return "ERR " + t;
                if (parts[0] == "TAKEOVER")
                {
                    string s = StopService();
                    if (!s.StartsWith("OK")) return s;
                }
                using var h = OpenAsService(arg, out int error);
                if (h.IsInvalid) return $"ERR open failed, error {error}";
                if (!Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int pid)) return "ERR client pid, error " + Marshal.GetLastWin32Error();
                IntPtr client = Native.OpenProcess(0x0040 /* PROCESS_DUP_HANDLE */, false, pid);
                if (client == IntPtr.Zero) return "ERR open client, error " + Marshal.GetLastWin32Error();
                try
                {
                    if (!Native.DuplicateHandle(Native.GetCurrentProcess(), h.DangerousGetHandle(), client, out IntPtr remote, 0, false, 2 /* DUPLICATE_SAME_ACCESS */))
                        return "ERR duplicate, error " + Marshal.GetLastWin32Error();
                    return "OK " + remote.ToInt64();
                }
                finally { Native.CloseHandle(client); }
            }
            default:
                return "ERR unknown command";
        }
    }

    static SafeFileHandle OpenAsService(string path, out int error)
    {
        error = 0;
        if (!Native.ImpersonateLoggedOnUser(_token)) { error = Marshal.GetLastWin32Error(); return new SafeFileHandle(IntPtr.Zero, false); }
        try
        {
            var h = DriverTransport.Open(path);
            if (h.IsInvalid) error = Marshal.GetLastWin32Error();
            return h;
        }
        finally { Native.RevertToSelf(); }
    }

    /// <summary>Gets a token with the service SID. Returns "" for success, else the reason.</summary>
    static string EnsureToken()
    {
        if (_token != IntPtr.Zero) return "";
        // First choice: a copy of the token of the running service.
        if (ServiceState(out int pid) == "Running" && pid != 0)
        {
            IntPtr process = Native.OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            if (process != IntPtr.Zero)
            {
                try
                {
                    if (Native.OpenProcessToken(process, 0x0002 | 0x0008 /* DUPLICATE | QUERY */, out IntPtr token))
                    {
                        bool ok = Native.DuplicateTokenEx(token, 0x02000000 /* MAXIMUM_ALLOWED */, IntPtr.Zero, 2 /* SecurityImpersonation */, 2 /* TokenImpersonation */, out _token);
                        int e = Marshal.GetLastWin32Error();
                        Native.CloseHandle(token);
                        if (ok) { Log.Write($"token: copy of the service process {pid}"); return ""; }
                        Log.Write($"DuplicateTokenEx error {e}");
                    }
                    else Log.Write($"OpenProcessToken error {Marshal.GetLastWin32Error()}");
                }
                finally { Native.CloseHandle(process); }
            }
            else Log.Write($"OpenProcess({pid}) error {Marshal.GetLastWin32Error()}");
        }
        // Second choice: a new LocalService logon with the service SID as an extra group (needs the SYSTEM account).
        try
        {
            if (!Native.ConvertStringSidToSidW(ServiceSid, out IntPtr sid)) return "ConvertStringSidToSid error " + Marshal.GetLastWin32Error();
            IntPtr groups = Marshal.AllocHGlobal(24); // TOKEN_GROUPS with one entry on x64
            Marshal.WriteInt64(groups, 0, 1);
            Marshal.WriteIntPtr(groups, 8, sid);
            Marshal.WriteInt64(groups, 16, 7); // MANDATORY | ENABLED_BY_DEFAULT | ENABLED
            bool ok = Native.LogonUserExExW("LocalService", "NT AUTHORITY", null, 5 /* LOGON32_LOGON_SERVICE */, 0, groups, out IntPtr primary,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            int error = Marshal.GetLastWin32Error();
            Marshal.FreeHGlobal(groups);
            if (!ok) return "could not copy the token of the service, and LogonUserExExW failed with error " + error;
            ok = Native.DuplicateTokenEx(primary, 0x02000000, IntPtr.Zero, 2, 2, out _token);
            error = Marshal.GetLastWin32Error();
            Native.CloseHandle(primary);
            if (!ok) return "DuplicateTokenEx error " + error;
            Log.Write("token: new LocalService logon with the service SID");
            return "";
        }
        catch (EntryPointNotFoundException) { return "could not copy the token of the service, and LogonUserExExW is not available"; }
    }

    static IntPtr OpenService(uint access)
    {
        IntPtr scm = Native.OpenSCManagerW(null, null, 1);
        if (scm == IntPtr.Zero) return IntPtr.Zero;
        IntPtr service = Native.OpenServiceW(scm, ServiceName, access);
        Native.CloseServiceHandle(scm);
        return service;
    }

    static string ServiceState(out int pid)
    {
        pid = 0;
        IntPtr service = OpenService(0x0004 /* QUERY_STATUS */);
        if (service == IntPtr.Zero) return "Unknown";
        try
        {
            Native.ServiceStatusProcess status;
            if (!Native.QueryServiceStatusEx(service, 0, &status, sizeof(Native.ServiceStatusProcess), out _)) return "Unknown";
            pid = status.ProcessId;
            return status.State switch { 1 => "Stopped", 2 => "StartPending", 3 => "StopPending", 4 => "Running", _ => "Other" + status.State };
        }
        finally { Native.CloseServiceHandle(service); }
    }

    static string StopService()
    {
        if (ServiceState(out _) == "Stopped") return "OK already stopped";
        // Copy the token while the service still runs. Later there is no process to copy it from.
        EnsureToken();
        IntPtr service = OpenService(0x0004 | 0x0020 /* QUERY_STATUS | STOP */);
        if (service == IntPtr.Zero) return "ERR open service, error " + Marshal.GetLastWin32Error();
        try
        {
            Native.ServiceStatusProcess status;
            if (!Native.ControlService(service, 1 /* STOP */, &status))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != 1062 /* not active */) return "ERR stop, error " + error;
            }
            for (int i = 0; i < 100; i++)
            {
                if (ServiceState(out _) == "Stopped") return "OK stopped";
                Thread.Sleep(100);
            }
            return "ERR the service did not stop in 10 s";
        }
        finally { Native.CloseServiceHandle(service); }
    }

    static string StartService()
    {
        if (ServiceState(out _) is "Running" or "StartPending") return "OK already running";
        IntPtr service = OpenService(0x0010 /* START */);
        if (service == IntPtr.Zero) return "ERR open service, error " + Marshal.GetLastWin32Error();
        try
        {
            return Native.StartServiceW(service, 0, IntPtr.Zero) ? "OK started" : "ERR start, error " + Marshal.GetLastWin32Error();
        }
        finally { Native.CloseServiceHandle(service); }
    }
}

public static class BrokerClient
{
    /// <summary>Sends one command. Returns the answer, or "ERR ..." when the broker does not answer.</summary>
    public static string Send(string command)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Broker.PipeName, PipeDirection.InOut);
            pipe.Connect(3000);
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, leaveOpen: true);
            writer.WriteLine(command);
            return reader.ReadLine() ?? "ERR no answer";
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return "ERR broker not reachable: " + e.Message;
        }
    }
}
