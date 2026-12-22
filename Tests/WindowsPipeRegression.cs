using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using FreeMemory.Core;
using Microsoft.Win32.SafeHandles;

[SupportedOSPlatform("windows")]
internal static class WindowsPipeRegression
{
    public static async Task Run()
    {
        await VerifyMessage("FMC1"u8.ToArray(), true);
        await VerifyMessage("FMD0"u8.ToArray(), false);
        await VerifyMessage("FMC1xy"u8.ToArray(), false);
        Console.WriteLine("OK: pipe nativo encapsulado no .NET recebe mensagem completa, identifica cliente e rejeita mensagem invalida ou excedente");
    }

    private static async Task VerifyMessage(byte[] message, bool expected)
    {
        string name = "FreeMemory.Test." + Guid.NewGuid().ToString("N");
        const uint access = 3 | 0x00080000 | 0x40000000;
        const uint mode = 4 | 2 | 8;
        using var handle = CreateNamedPipe($@"\\.\pipe\{name}", access, mode, 1, 4097, 8, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new InvalidOperationException($"CreateNamedPipe: {Marshal.GetLastPInvokeError()}");

        using var server = new NamedPipeServerStream(PipeDirection.InOut, true, false, handle);
        using var client = new NamedPipeClientStream(".", name, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task connected = server.WaitForConnectionAsync(timeout.Token);
        await client.ConnectAsync(timeout.Token);
        await connected;

        client.ReadMode = PipeTransmissionMode.Message;
        await client.WriteAsync(message, timeout.Token);
        bool accepted = await CleanupProtocol.ReadCleanupRequestAsync(server, timeout.Token);
        if (accepted != expected)
            throw new Exception("Validação de mensagem do pipe incorreta.");

        if (accepted)
        {
            using var current = WindowsIdentity.GetCurrent();
            string? identifiedSid = null;
            var interactiveSid = new SecurityIdentifier("S-1-5-4");
            var networkSid = new SecurityIdentifier("S-1-5-2");
            var currentPrincipal = new WindowsPrincipal(current);
            bool? identifiedInteractive = null, identifiedNetwork = null;
            server.RunAsClient(() =>
            {
                using var identity = WindowsIdentity.GetCurrent(true);
                identifiedSid = identity?.User?.Value;
                if (identity != null)
                {
                    var principal = new WindowsPrincipal(identity);
                    identifiedInteractive = principal.IsInRole(interactiveSid);
                    identifiedNetwork = principal.IsInRole(networkSid);
                }
            });
            if (identifiedSid is null || identifiedSid != current.User?.Value)
                throw new Exception("Identificação do usuário do pipe incorreta.");
            if (identifiedInteractive != currentPrincipal.IsInRole(interactiveSid) ||
                identifiedNetwork != currentPrincipal.IsInRole(networkSid))
                throw new Exception("Identificação dos grupos de logon do cliente incorreta.");
            // Only test the transport with fictional readings. No Windows cache call.
            var fake = new OptimizationResult(OptimizationState.Reduced, new(500, 1000), new(200, 900));
            await server.WriteAsync(CleanupProtocol.Encode(fake), timeout.Token);
            // The installed service exits after replying; the client must still
            // receive the complete message after the server closes its handle.
            server.Dispose();
            var reply = new byte[CleanupProtocol.MaximumReply + 1];
            int count = await client.ReadAsync(reply, timeout.Token);
            if (!client.IsMessageComplete || CleanupProtocol.Decode(reply.AsSpan(0, count)) != fake)
                throw new Exception("Resposta de teste incorreta.");
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipe(string name, uint access, uint mode, uint instances,
        uint outBuffer, uint inBuffer, uint timeout, IntPtr attributes);
}
