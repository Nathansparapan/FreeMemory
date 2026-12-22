using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace FreeMemory;

public static class InteractiveLaunchToken
{
    // Defense-in-depth for --pos-instalacao. The installer separately verifies the
    // original logon and Explorer identity before it creates this process.
    public static bool IsOrdinaryUser()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            using var process = Process.GetCurrentProcess();
            return process.SessionId != 0 &&
                ServiceLayout.IsAuthorizedAccount(identity, ServiceLayout.InteractiveUserSid) &&
                !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) &&
                GetTokenInformation(identity.AccessToken, 20, out int elevated, sizeof(int), out _) && elevated == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass,
        out int information, int length, out int returnedLength);
}
