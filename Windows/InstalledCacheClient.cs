using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using FreeMemory.Core;
using Microsoft.Win32.SafeHandles;

namespace FreeMemory;

public static class InstalledCacheClient
{
    private const uint ServiceQueryConfig = 0x0001, ServiceQueryStatus = 0x0004, ServiceStart = 0x0010;

    // Null means the service is absent, so the portable application can try its existing token.
    public static OptimizationResult? TryOptimize(CancellationToken cancellation = default,
        Func<bool>? mayRequest = null)
    {
        cancellation.ThrowIfCancellationRequested();
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return Failure(Marshal.GetLastPInvokeError());

        using var service = OpenService(manager, ServiceLayout.Name, ServiceQueryConfig | ServiceQueryStatus | ServiceStart);
        if (service.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            return error == 1060 ? null : Failure(error);
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!ServiceLayout.TryReadAuthorizedSid(out var sid))
                return new(OptimizationState.AuthorizationUnavailable, Detail: "A configuração protegida do componente não pôde ser verificada.");
            if (!ServiceLayout.IsAuthorizedAccount(identity, sid))
                return new(OptimizationState.PermissionDenied, Detail: "O usuário atual não possui autorização para o componente instalado.");

            if (!IsExpectedService(service))
                return new(OptimizationState.AuthorizationUnavailable, Detail: "A instalação do componente não passou pela verificação de identidade.");

            cancellation.ThrowIfCancellationRequested();
            if (mayRequest is not null && !mayRequest()) return PressureUnavailable();
            cancellation.ThrowIfCancellationRequested();
            var status = ReadStatus(service);
            if (status.State == 1 && !StartService(service, 0, IntPtr.Zero))
            {
                int error = Marshal.GetLastPInvokeError();
                if (error != 1056) return Failure(error);
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            return ConnectAndRequest(service, timeout.Token, mayRequest).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidDataException
            or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            string reason = ex is OperationCanceledException ? "Tempo de resposta esgotado"
                : ex is Win32Exception native ? $"Falha de comunicação (Windows {native.NativeErrorCode})"
                : $"Falha de comunicação (0x{ex.HResult:X8})";
            return new(OptimizationState.Unavailable, Detail: $"{reason}. Nenhuma liberação foi confirmada.");
        }
    }

    private static OptimizationResult PressureUnavailable() => new(OptimizationState.Unavailable,
        Detail: "As condições de memória não puderam ser confirmadas. Nenhuma solicitação de limpeza enviada.");

    private static async Task<OptimizationResult> ConnectAndRequest(ServiceHandle service, CancellationToken cancellation,
        Func<bool>? mayRequest)
    {
        const PipeAccessRights access = PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize;
        using var pipe = new NamedPipeClientStream(".", ServiceLayout.PipeName, access, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification, HandleInheritability.None);
        await pipe.ConnectAsync(cancellation);
        var status = ReadStatus(service);
        if (status.State != 4 || status.ProcessId == 0 ||
            !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid) || pid != status.ProcessId ||
            !GetNamedPipeServerSessionId(pipe.SafePipeHandle, out uint session) || session != 0)
            return new(OptimizationState.Unavailable, Detail: "Identidade do serviço não confirmada. Nenhuma solicitação enviada.");

        // The interactive account cannot open the LocalService process. Authenticate
        // the kernel-reported pipe PID and isolated service session against the SCM,
        // rechecking the protected executable configuration and running status.
        var verifiedStatus = ReadStatus(service);
        if (!IsExpectedService(service) || verifiedStatus.State != 4 || verifiedStatus.ProcessId != pid)
            return new(OptimizationState.Unavailable, Detail: "Executável do serviço não confirmado. Nenhuma solicitação enviada.");

        cancellation.ThrowIfCancellationRequested();
        if (mayRequest is not null && !mayRequest()) return PressureUnavailable();
        pipe.ReadMode = PipeTransmissionMode.Message;
        await pipe.WriteAsync(CleanupProtocol.Request.ToArray(), cancellation);
        var reply = new byte[CleanupProtocol.MaximumReply + 1];
        int count = await pipe.ReadAsync(reply, cancellation);
        if (!pipe.IsMessageComplete || count > CleanupProtocol.MaximumReply)
            throw new InvalidDataException("Resposta incompleta.");
        return CleanupProtocol.Decode(reply.AsSpan(0, count));
    }

    private static bool IsExpectedService(ServiceHandle service)
    {
        QueryServiceConfig(service, IntPtr.Zero, 0, out uint size);
        if (size == 0 || size > 8192) return false;
        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (!QueryServiceConfig(service, buffer, size, out _)) return false;
            var config = Marshal.PtrToStructure<ServiceConfig>(buffer);
            string? binary = Marshal.PtrToStringUni(config.BinaryPath);
            if (binary is not null && binary.Length >= 2 && binary[0] == '"' && binary[^1] == '"')
                binary = binary[1..^1];
            return config.Type == 0x10 && config.StartType == 3 &&
                string.Equals(binary, ServiceLayout.ServiceExecutable, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Marshal.PtrToStringUni(config.StartName), @"NT AUTHORITY\LocalService", StringComparison.OrdinalIgnoreCase);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static ServiceStatusProcess ReadStatus(ServiceHandle service)
    {
        if (!QueryServiceStatusEx(service, 0, out var status, (uint)Marshal.SizeOf<ServiceStatusProcess>(), out _))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        return status;
    }

    private static OptimizationResult Failure(int error) => error == 5
        ? new(OptimizationState.PermissionDenied, Detail: "A conta atual não possui acesso ao componente de limpeza instalado.")
        : new(OptimizationState.Unavailable, Detail: $"O componente de limpeza está indisponível (código {error}).");

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceConfig
    {
        public uint Type, StartType, ErrorControl;
        public IntPtr BinaryPath, LoadOrderGroup;
        public uint Tag;
        public IntPtr Dependencies, StartName, DisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint Type, State, Controls, Win32ExitCode, ServiceExitCode, Checkpoint, WaitHint, ProcessId, Flags;
    }

    private sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ServiceHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ServiceHandle OpenService(ServiceHandle manager, string service, uint access);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfig(ServiceHandle service, IntPtr config, uint size, out uint needed);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(ServiceHandle service, uint level, out ServiceStatusProcess status, uint size, out uint needed);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartService(ServiceHandle service, uint count, IntPtr arguments);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint session);
}
