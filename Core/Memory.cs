namespace FreeMemory.Core;

public sealed record MemorySample(DateTimeOffset Time, ulong Total, ulong Available,
    ulong Committed, ulong CommitLimit, double? PagesIn, double? PagesOut,
    ulong? FileCacheResident = null, ulong? ModifiedPages = null,
    ulong? FileCacheHardMinimum = null, bool? LowMemory = null)
{
    public double AvailableRatio => Total == 0 ? double.NaN : (double)Available / Total;
    public double CommitRatio => CommitLimit == 0 ? double.NaN : (double)Committed / CommitLimit;
    public bool IsValid => Total > 0 && Available <= Total && CommitLimit > 0;
}
