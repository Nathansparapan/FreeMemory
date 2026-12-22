using System.ComponentModel;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using FreeMemory.Core;
using Microsoft.Win32.SafeHandles;

namespace FreeMemory;

internal sealed class CleanupServer(string authorizedSid)
{
    public async Task Run(CancellationToken cancellation)
    {
        using var pipe = OpenPipe();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        await pipe.WaitForConnectionAsync(timeout.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        if (!await CleanupProtocol.ReadCleanupRequestAsync(pipe, timeout.Token))
            return;

        bool authorized = false;
        try
        {
            pipe.RunAsClient(() =>
            {
                using var identity = WindowsIdentity.GetCurrent(true);
                authorized = identity != null && ServiceLayout.IsAuthorizedAccount(identity, authorizedSid);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception
            or System.Security.SecurityException or InvalidOperationException)
        {
            await Reply(pipe, new(OptimizationState.PermissionDenied,
                Detail: $"Não foi possível identificar a conta solicitante (código 0x{ex.HResult:X8})."), timeout.Token);
            return;
        }

        if (!authorized || !Program.RestrictedIdentity())
        {
            await Reply(pipe, new(OptimizationState.PermissionDenied, Detail: "Conta sem autorização para esta limpeza."), timeout.Token);
            return;
        }

        timeout.Token.ThrowIfCancellationRequested();
        if (!ServiceLayout.StateIsProtected() || !ServiceLayout.TryReadAuthorizedSid(out var configured) ||
            configured != authorizedSid)
        {
            await Reply(pipe, new(OptimizationState.AuthorizationUnavailable, Detail: "Configuração da instalação indisponível."), timeout.Token);
            return;
        }

        var reservation = ReserveAttempt();
        timeout.Token.ThrowIfCancellationRequested();
        var result = reservation ?? WindowsCacheOptimizer.Optimize();
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await Reply(pipe, result, timeout.Token);
    }

    private static OptimizationResult? ReserveAttempt()
    {
        // Created and ACL-protected by the MSI. Absence/corruption fails closed.
        try
        {
            using var state = new FileStream(ServiceLayout.StateFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            if (state.Length is <= 0 or > 32) return new(OptimizationState.Unavailable, Detail: "Estado do intervalo indisponível.");
            using var reader = new StreamReader(state, Encoding.ASCII, false, 32, true);
            var text = reader.ReadToEnd().Trim();
            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ||
                ticks < 0 || ticks > DateTimeOffset.MaxValue.UtcTicks)
                return new(OptimizationState.Unavailable, Detail: "Estado do intervalo inválido.");
            var now = DateTimeOffset.UtcNow;
            var last = ticks == 0 ? (DateTimeOffset?)null : new DateTimeOffset(ticks, TimeSpan.Zero);
            if (!CleanupProtocol.MayAttempt(last, now))
                return new(OptimizationState.RateLimited, Detail: "Aguarde pelo menos 60 segundos entre tentativas de limpeza.");
            byte[] data = Encoding.ASCII.GetBytes(now.UtcTicks.ToString(CultureInfo.InvariantCulture));
            state.Position = 0;
            state.Write(data);
            state.SetLength(data.Length);
            state.Flush(true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(OptimizationState.Unavailable, Detail: "Não foi possível reservar o intervalo da limpeza.");
        }
    }

    private static Task Reply(NamedPipeServerStream pipe, OptimizationResult result, CancellationToken token) =>
        pipe.WriteAsync(CleanupProtocol.Encode(result), token).AsTask();

    private NamedPipeServerStream OpenPipe()
    {
        // No remote clients; first and only instance; the allowed client receives data rights,
        // never FILE_CREATE_PIPE_INSTANCE. LocalService plus its restricting service SID own the pipe.
        const uint access = 3 | 0x00080000 | 0x40000000;
        const uint mode = 4 | 2 | 8;
        uint clientRights = (uint)(PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize);
        string sddl = $"D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;LS)(A;;GA;;;{ServiceLayout.ServiceSid})(A;;0x{clientRights:X};;;{authorizedSid})";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out IntPtr descriptor, out _))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var attributes = new SecurityAttributes { Length = (uint)Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor };
            var handle = CreateNamedPipe($@"\\.\pipe\{ServiceLayout.PipeName}", access, mode, 1,
                CleanupProtocol.MaximumReply + 1, 8, 0, ref attributes);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle);
        }
        finally { LocalFree(descriptor); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public uint Length;
        public IntPtr Descriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool Inherit;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision,
        out IntPtr descriptor, out uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr pointer);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipe(string name, uint openMode, uint pipeMode, uint maxInstances,
        uint outBuffer, uint inBuffer, uint defaultTimeout, ref SecurityAttributes attributes);
}
