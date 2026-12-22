namespace FreeMemory.Core;

// The UI dispatcher owns this schedule. The clock is injectable for deterministic tests.
public sealed class OptimizationSchedule(TimeProvider clock)
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SustainedPressure = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaximumSampleGap = TimeSpan.FromSeconds(5);
    private long lastCheck;
    private long? pressureSince, lastSample, lastAttempt;
    private bool stopped;

    public bool Enabled { get; private set; }
    public bool Busy { get; private set; }

    public void SetEnabled(bool enabled)
    {
        if (stopped || Enabled == enabled) return;
        Enabled = enabled;
        lastCheck = clock.GetTimestamp();
        pressureSince = lastSample = null;
    }

    public void Observe(MemorySample? sample)
    {
        if (!Enabled || stopped) return;
        long now = clock.GetTimestamp();
        var age = sample is null ? TimeSpan.MaxValue : clock.GetUtcNow() - sample.Time;
        if (age < TimeSpan.Zero || age > MaximumSampleGap || !HasPressureAndExcessCache(sample))
        {
            pressureSince = lastSample = null;
            return;
        }

        if (lastSample is null || clock.GetElapsedTime(lastSample.Value, now) > MaximumSampleGap)
            pressureSince = now;
        lastSample = now;
    }

    public bool TryBeginAutomatic()
    {
        long now = clock.GetTimestamp();
        if (!Enabled || stopped || clock.GetElapsedTime(lastCheck, now) < CheckInterval)
            return false;
        lastCheck = now;
        if (Busy || pressureSince is null || lastSample is null ||
            clock.GetElapsedTime(pressureSince.Value, now) < SustainedPressure ||
            clock.GetElapsedTime(lastSample.Value, now) > MaximumSampleGap ||
            (lastAttempt is { } previous && clock.GetElapsedTime(previous, now) < CheckInterval))
            return false;

        Busy = true;
        return true;
    }

    public bool TryBeginManual()
    {
        if (stopped || Busy) return false;
        Busy = true;
        return true;
    }

    public void Complete(bool automatic, OptimizationResult result)
    {
        if (!Busy) return;
        Busy = false;
        lastAttempt = clock.GetTimestamp();
        // Require fresh sustained pressure after any operation.
        pressureSince = lastSample = null;
        // An unavailable/unverified/unsuccessful automatic request requires a new opt-in.
        if (automatic && result.State is not (OptimizationState.Reduced or OptimizationState.RateLimited))
            SetEnabled(false);
    }

    public void Stop()
    {
        SetEnabled(false);
        stopped = true;
    }

    public static bool HasPressureAndExcessCache(MemorySample? sample)
    {
        const ulong MiB = 1024 * 1024;
        if (sample is not { IsValid: true, LowMemory: true, FileCacheResident: { } resident,
            ModifiedPages: { } modified, FileCacheHardMinimum: { } hardMinimum } ||
            sample.AvailableRatio > 0.10 || sample.Committed > sample.CommitLimit || resident > sample.Total - sample.Available ||
            modified > sample.Total || hardMinimum > resident)
            return false;

        // Only the resident file-cache working set is targeted by the existing service.
        // Exclude a soft safety reserve, the hard minimum, and the measured modified list.
        // This is a conservative opportunity estimate, not a guaranteed byte recovery.
        ulong reserve = Math.Max(256 * MiB, sample.Total / 50);
        ulong aboveMinimum = resident - hardMinimum;
        if (aboveMinimum <= modified || aboveMinimum - modified <= reserve) return false;
        ulong estimatedExcess = aboveMinimum - modified - reserve;
        return estimatedExcess >= Math.Max(512 * MiB, sample.Total / 20);
    }
}
