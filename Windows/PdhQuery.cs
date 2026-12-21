using System.Runtime.InteropServices;

namespace FreeMemory;

internal sealed class PdhQuery : IDisposable
{
    private IntPtr query;

    public PdhQuery()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) query = IntPtr.Zero;
    }

    public bool IsOpen => query != IntPtr.Zero;

    public IntPtr Add(string path)
    {
        return IsOpen && PdhAddEnglishCounter(query, path, IntPtr.Zero, out var counter) == 0
            ? counter : IntPtr.Zero;
    }

    public bool Collect() => IsOpen && PdhCollectQueryData(query) == 0;

    public static double? Read(IntPtr counter)
    {
        if (counter == IntPtr.Zero || PdhGetFormattedCounterValue(counter, 0x200, IntPtr.Zero, out var value) != 0)
            return null;
        return value.Status <= 1 && double.IsFinite(value.Value) && value.Value >= 0 ? value.Value : null;
    }

    public void Dispose()
    {
        if (query != IntPtr.Zero) PdhCloseQuery(query);
        query = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValue
    {
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, IntPtr userData, out IntPtr handle);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
