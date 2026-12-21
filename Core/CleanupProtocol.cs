using System.Text.Json;
using System.IO.Pipes;
using System.Runtime.Versioning;

namespace FreeMemory.Core;

public static class CleanupProtocol
{
    public const int MaximumReply = 4096;
    public static ReadOnlySpan<byte> Request => "FMC1"u8;
    public static TimeSpan Cooldown => TimeSpan.FromSeconds(60);

    public static bool IsCleanupRequest(ReadOnlySpan<byte> message, bool complete) =>
        complete && message.SequenceEqual(Request);

    [SupportedOSPlatform("windows")]
    public static async ValueTask<bool> ReadCleanupRequestAsync(PipeStream pipe, CancellationToken cancellation)
    {
        // A stream constructed from a native handle starts with byte mode cached
        // by .NET, even if CreateNamedPipe already selected message mode.
        pipe.ReadMode = PipeTransmissionMode.Message;
        byte[] request = new byte[Request.Length + 1];
        int count = await pipe.ReadAsync(request, cancellation);
        return count == Request.Length && IsCleanupRequest(request.AsSpan(0, count), pipe.IsMessageComplete);
    }

    public static bool MayAttempt(DateTimeOffset? last, DateTimeOffset now) =>
        last is null || now - last.Value >= Cooldown;

    public static byte[] Encode(OptimizationResult result)
    {
        var reply = JsonSerializer.SerializeToUtf8Bytes(result);
        if (reply.Length > MaximumReply) throw new InvalidDataException("Resposta excessiva.");
        return reply;
    }

    public static OptimizationResult Decode(ReadOnlySpan<byte> reply)
    {
        if (reply.IsEmpty || reply.Length > MaximumReply) throw new InvalidDataException("Resposta inválida.");
        var result = JsonSerializer.Deserialize<OptimizationResult>(reply);
        if (result is null || !Enum.IsDefined(result.State))
            throw new InvalidDataException("Estado inválido.");
        bool measured = result.State is OptimizationState.Reduced or OptimizationState.NoReduction;
        if (measured && (result.Before is null || result.After is null ||
            (result.State == OptimizationState.Reduced) != (result.ReducedBytes > 0)))
            throw new InvalidDataException("Medição inválida.");
        if (!measured && result.After != null)
            throw new InvalidDataException("Medição incompatível com o resultado.");
        return result;
    }
}
