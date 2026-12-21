namespace FreeMemory.Core;

public sealed record ProcessReading(int Pid, DateTime Start, string Name, long PrivateBytes);
public sealed record Snapshot(DateTimeOffset Time, MemorySample? Memory, IReadOnlyList<ProcessReading> Processes);
public sealed record ProcessRow(string Name, int Pid, long PrivateBytes, long? Growth, double? Seconds);

public static class ProcessHistory
{
    public static IReadOnlyList<ProcessRow> Rank(Snapshot current, IEnumerable<Snapshot> history)
    {
        var oldest = new Dictionary<(int, DateTime), (long Bytes, DateTimeOffset Time)>();
        foreach (var snapshot in history.Where(s => s.Time < current.Time &&
                     current.Time - s.Time <= TimeSpan.FromSeconds(60)).OrderBy(s => s.Time))
            foreach (var process in snapshot.Processes)
                oldest.TryAdd((process.Pid, process.Start), (process.PrivateBytes, snapshot.Time));

        return current.Processes.Select(p =>
        {
            if (oldest.TryGetValue((p.Pid, p.Start), out var prior))
                return new ProcessRow(p.Name, p.Pid, p.PrivateBytes,
                    p.PrivateBytes - prior.Bytes, (current.Time - prior.Time).TotalSeconds);
            return new ProcessRow(p.Name, p.Pid, p.PrivateBytes, null, null);
        }).ToArray();
    }
}
