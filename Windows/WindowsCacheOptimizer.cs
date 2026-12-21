using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using FreeMemory.Core;

namespace FreeMemory;

public static class WindowsCacheOptimizer
{
    private const uint TokenQuery = 0x0008;
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint PrivilegeEnabled = 0x0002;

    public static OptimizationResult Optimize()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenQuery | TokenAdjustPrivileges, out var token))
        {
            int error = Marshal.GetLastPInvokeError();
            token?.Dispose();
            return CacheOptimization.FromFailure(Failure(error));
        }

        using (token)
        {
            if (!LookupPrivilegeValue(null, "SeIncreaseQuotaPrivilege", out var luid))
                return CacheOptimization.FromFailure(Failure(Marshal.GetLastPInvokeError()));

            var requested = new TokenPrivileges { Count = 1, Luid = luid, Attributes = PrivilegeEnabled };
            bool adjusted = AdjustTokenPrivileges(token, false, in requested,
                (uint)Marshal.SizeOf<TokenPrivileges>(), out var previous, out _);
            int error = Marshal.GetLastPInvokeError();
            if (!adjusted || error != 0)
                return CacheOptimization.FromFailure(Failure(error));

            OptimizationResult result;
            int restoreError = 0;
            try
            {
                using var counters = new PdhQuery();
                var cache = counters.Add(@"\Memory\System Cache Resident Bytes");
                CacheReading? Measure()
                {
                    if (!counters.Collect() || PdhQuery.Read(cache) is not { } bytes || bytes >= ulong.MaxValue)
                        return null;
                    var memory = WindowsSampler.ReadSystemMemory(DateTimeOffset.Now);
                    return memory is { Total: > 0 } && memory.Available <= memory.Total && bytes <= memory.Total
                        ? new CacheReading((ulong)bytes, memory.Available) : null;
                }
                result = CacheOptimization.Run(Measure, Flush);
            }
            finally
            {
                if (previous.Count != 0)
                {
                    bool restored = RestoreTokenPrivileges(token, false, in previous, 0, IntPtr.Zero, IntPtr.Zero);
                    restoreError = Marshal.GetLastPInvokeError();
                    if (!restored && restoreError == 0) restoreError = 31;
                }
            }

            if (restoreError != 0)
                result = result with
                {
                    Detail = $"{result.Detail} Não foi possível restaurar o estado do privilégio (código {restoreError}). Encerre o aplicativo."
                };
            return result;
        }
    }

    private static CacheCommandResult Flush()
    {
        // Documented one-shot file-cache flush. Flags 0 retain current cache-limit settings.
        return SetSystemFileCacheSize(UIntPtr.MaxValue, UIntPtr.MaxValue, 0)
            ? new(CacheCommandState.Completed)
            : Failure(Marshal.GetLastPInvokeError());
    }

    private static CacheCommandResult Failure(int error) => error switch
    {
        5 or 1300 or 1314 => new(CacheCommandState.PermissionDenied,
            "O Windows exige permissão para liberar o cache de arquivos. O monitor pode continuar normalmente."),
        1 or 50 or 120 or 127 => new(CacheCommandState.Unavailable,
            $"A limpeza de cache não está disponível neste Windows (código {error})."),
        _ => new(CacheCommandState.Failed, $"O Windows recusou a operação (código {error}).")
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint Low;
        public int High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint Count;
        public Luid Luid;
        public uint Attributes;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token,
        [MarshalAs(UnmanagedType.Bool)] bool disableAll, in TokenPrivileges requested,
        uint bufferSize, out TokenPrivileges previous, out uint returnLength);

    [DllImport("advapi32.dll", EntryPoint = "AdjustTokenPrivileges", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RestoreTokenPrivileges(SafeAccessTokenHandle token,
        [MarshalAs(UnmanagedType.Bool)] bool disableAll, in TokenPrivileges requested,
        uint bufferSize, IntPtr previous, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSystemFileCacheSize(UIntPtr minimum, UIntPtr maximum, uint flags);
}

