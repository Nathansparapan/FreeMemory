using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using FreeMemory.Core;
using Microsoft.Win32.SafeHandles;

namespace FreeMemory;

public sealed class WindowsSampler : IDisposable
{
    private PdhQuery? query;
    private IntPtr pagesIn;
    private IntPtr pagesOut;
    private IntPtr fileCache;
    private IntPtr modifiedPages;
    private readonly SafeWaitHandle lowMemory = CreateMemoryResourceNotification(0);
    private bool hasPreviousPdhSample;

    public Snapshot Capture()
    {
        var time = DateTimeOffset.Now;
        var memory = ReadMemory(time);
        var processes = new List<ProcessReading>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    processes.Add(new(process.Id, process.StartTime.ToUniversalTime(),
                        process.ProcessName, process.PrivateMemorySize64));
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Processes can exit or deny access during enumeration.
                }
            }
        }
        return new(time, memory, processes);
    }

    private MemorySample? ReadMemory(DateTimeOffset time)
    {
        if (query?.IsOpen != true)
        {
            query?.Dispose();
            query = new PdhQuery();
            pagesIn = query.Add(@"\Memory\Pages Input/sec");
            pagesOut = query.Add(@"\Memory\Pages Output/sec");
            fileCache = query.Add(@"\Memory\System Cache Resident Bytes");
            modifiedPages = query.Add(@"\Memory\Modified Page List Bytes");
            hasPreviousPdhSample = false;
        }
        bool collected = query.Collect();
        bool rateReady = collected && hasPreviousPdhSample;
        hasPreviousPdhSample = collected;
        var memory = ReadSystemMemory(time, rateReady ? PdhQuery.Read(pagesIn) : null,
            rateReady ? PdhQuery.Read(pagesOut) : null);
        return collected ? ReadAutomaticMeasurements(memory, fileCache, modifiedPages, lowMemory) : memory;
    }

    // Recheck current pressure just before the already-authorized pipe request.
    public static MemorySample? ReadAutomaticMemory()
    {
        using var notification = CreateMemoryResourceNotification(0);
        using var counters = new PdhQuery();
        var cache = counters.Add(@"\Memory\System Cache Resident Bytes");
        var modified = counters.Add(@"\Memory\Modified Page List Bytes");
        return counters.Collect() ? ReadAutomaticMeasurements(ReadSystemMemory(DateTimeOffset.Now),
            cache, modified, notification) : null;
    }

    private static MemorySample? ReadAutomaticMeasurements(MemorySample? memory, IntPtr cache,
        IntPtr modified, SafeWaitHandle notification)
    {
        if (memory is null) return null;
        ulong? Bytes(IntPtr counter) => PdhQuery.Read(counter) is { } value && value < ulong.MaxValue &&
            value <= memory.Total ? (ulong)value : null;
        bool? low = !notification.IsInvalid && QueryMemoryResourceNotification(notification, out bool state)
            ? state : null;
        ulong? minimum = GetSystemFileCacheSize(out UIntPtr minimumBytes, out _, out uint flags)
            ? ((flags & 4) != 0 ? minimumBytes.ToUInt64() : 0UL) : null;
        return memory with { FileCacheResident = Bytes(cache), ModifiedPages = Bytes(modified),
            FileCacheHardMinimum = minimum, LowMemory = low };
    }

    internal static MemorySample? ReadSystemMemory(DateTimeOffset time, double? pagesIn = null, double? pagesOut = null)
    {
        if (!GetPerformanceInfo(out var info, (uint)Marshal.SizeOf<PerformanceInfo>()))
            return null;
        ulong Bytes(UIntPtr pages) => pages.ToUInt64() * info.PageSize.ToUInt64();
        return new(time, Bytes(info.PhysicalTotal), Bytes(info.PhysicalAvailable),
            Bytes(info.CommitTotal), Bytes(info.CommitLimit), pagesIn, pagesOut);
    }

    public void Dispose()
    {
        query?.Dispose();
        lowMemory.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInfo
    {
        public uint Size;
        public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable,
            SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPerformanceInfo(out PerformanceInfo info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeWaitHandle CreateMemoryResourceNotification(uint notificationType);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryMemoryResourceNotification(SafeWaitHandle notification,
        [MarshalAs(UnmanagedType.Bool)] out bool state);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemFileCacheSize(out UIntPtr minimum, out UIntPtr maximum, out uint flags);
}

