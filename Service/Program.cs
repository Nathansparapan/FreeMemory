using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace FreeMemory;

internal static class Program
{
    private static readonly ServiceMain NativeMain = RunService;
    private static readonly ServiceHandler NativeHandler = HandleControl;
    private static readonly CancellationTokenSource Stop = new();
    private static IntPtr statusHandle;
    private static readonly object StatusLock = new();

    private static int Main()
    {
        // A direct invocation is never a cleanup entry point.
        var table = new[] { new ServiceTableEntry { Name = ServiceLayout.Name, Main = NativeMain }, new ServiceTableEntry() };
        return StartServiceCtrlDispatcher(table) ? 0 : Marshal.GetLastPInvokeError();
    }

    private static void RunService(uint argumentCount, IntPtr arguments)
    {
        statusHandle = RegisterServiceCtrlHandlerEx(ServiceLayout.Name, NativeHandler, IntPtr.Zero);
        if (statusHandle == IntPtr.Zero) return;
        Report(2);
        uint exit = 0;
        try
        {
            if (argumentCount != 1 || !string.Equals(Environment.ProcessPath, ServiceLayout.ServiceExecutable,
                    StringComparison.OrdinalIgnoreCase) || !RestrictedIdentity() ||
                !ServiceLayout.TryReadAuthorizedSid(out var sid) || !ServiceLayout.StateIsProtected())
            {
                exit = 5;
                return;
            }
            Report(4);
            new CleanupServer(sid).Run(Stop.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            exit = 31;
        }
        finally { Report(1, exit); }
    }

    internal static bool RestrictedIdentity()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value == "S-1-5-19" &&
            identity.Groups?.Any(g => g.Value == ServiceLayout.ServiceSid) == true &&
            IsTokenRestricted(identity.AccessToken) &&
            HasOnlyRequiredPrivileges(identity.AccessToken);
    }

    private static bool HasOnlyRequiredPrivileges(SafeAccessTokenHandle token)
    {
        if (!LookupPrivilegeValue(null, "SeIncreaseQuotaPrivilege", out long quota) ||
            !LookupPrivilegeValue(null, "SeChangeNotifyPrivilege", out long traversal))
            return false;

        GetTokenInformation(token, 3, IntPtr.Zero, 0, out uint size);
        if (size < 4 || size > 4096) return false;
        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (!GetTokenInformation(token, 3, buffer, size, out _)) return false;
            int count = Marshal.ReadInt32(buffer);
            if (count < 1 || count > (size - 4) / 12) return false;
            bool quotaPresent = false;
            for (int i = 0; i < count; i++)
            {
                // TOKEN_PRIVILEGES is a DWORD followed by LUID_AND_ATTRIBUTES entries.
                long privilege = Marshal.ReadInt64(buffer, 4 + i * 12);
                if (privilege == quota) quotaPresent = true;
                else if (privilege != traversal) return false;
            }
            return quotaPresent;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static uint HandleControl(uint control, uint eventType, IntPtr data, IntPtr context)
    {
        if (control == 1)
        {
            Report(3);
            Stop.Cancel();
        }
        return 0;
    }

    private static void Report(uint state, uint exitCode = 0)
    {
        lock (StatusLock)
        {
            var status = new ServiceStatus
            {
                Type = 0x10, State = state, Controls = state == 4 ? 1u : 0u,
                ExitCode = exitCode, Checkpoint = state is 2 or 3 ? 1u : 0u,
                WaitHint = state is 2 or 3 ? 10000u : 0u
            };
            SetServiceStatus(statusHandle, ref status);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ServiceMain(uint argumentCount, IntPtr arguments);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint ServiceHandler(uint control, uint eventType, IntPtr data, IntPtr context);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ServiceTableEntry
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Name;
        [MarshalAs(UnmanagedType.FunctionPtr)] public ServiceMain? Main;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint Type, State, Controls, ExitCode, ServiceExitCode, Checkpoint, WaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceCtrlDispatcher([In] ServiceTableEntry[] table);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterServiceCtrlHandlerEx(string name, ServiceHandler handler, IntPtr context);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceStatus(IntPtr statusHandle, ref ServiceStatus status);
    [DllImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsTokenRestricted(SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValue(string? system, string privilege, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass,
        IntPtr information, uint length, out uint needed);
}
