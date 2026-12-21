using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using FreeMemory.Core;

namespace FreeMemory;

public sealed class WindowsSampler : IDisposable
{
    private PdhQuery? query;
    private IntPtr pagesIn;
    private IntPtr pagesOut;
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
        }
        bool collected = query.Collect();
        bool rateReady = collected && hasPreviousPdhSample;
        hasPreviousPdhSample = collected;
        return ReadSystemMemory(time, rateReady ? PdhQuery.Read(pagesIn) : null,
            rateReady ? PdhQuery.Read(pagesOut) : null);
    }

    internal static MemorySample? ReadSystemMemory(DateTimeOffset time, double? pagesIn = null, double? pagesOut = null)
    {
        if (!GetPerformanceInfo(out var info, (uint)Marshal.SizeOf<PerformanceInfo>()))
            return null;
        ulong Bytes(UIntPtr pages) => pages.ToUInt64() * info.PageSize.ToUInt64();
        return new(time, Bytes(info.PhysicalTotal), Bytes(info.PhysicalAvailable),
            Bytes(info.CommitTotal), Bytes(info.CommitLimit), pagesIn, pagesOut);
    }

    public void Dispose() => query?.Dispose();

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
}

