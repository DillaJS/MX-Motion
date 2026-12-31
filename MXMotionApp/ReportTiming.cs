namespace MXMotion;

// A system-wide low-level callback sees delivered motion, not the configured
// USB polling rate. Ignore pauses and estimate only from physical motion.
// No per-device database, raw input driver or calibration step is required.
internal sealed class ReportTiming
{
    const int Window = 9;
    readonly double[] intervals = new double[Window];
    int count, write;
    double outputPeriod;
    bool bypass;
    public double EstimateMs { get; private set; }
    public double RampMs { get; private set; } = Pump.RampMs;

    public void Configure(int rate)
    {
        outputPeriod = 1000d / (Cadence.Supported(rate) ? rate : Cadence.DefaultRate);
        Reset();
    }
    public void Reset()
    {
        count = write = 0;
        EstimateMs = 0;
        RampMs = Pump.RampMs;
        bypass = false;
    }

    public bool ShouldInterpolate(double gap)
    {
        if (gap >= 32 || gap < 0)
        {
            Reset();
            return false;
        }
        intervals[write] = gap;
        write = (write + 1) % Window;
        if (count < Window) count++;

        Span<double> samples = stackalloc double[Window];
        intervals.AsSpan(0, count).CopyTo(samples);
        samples = samples[..count];
        samples.Sort();
        int trim = count / 4;
        double sum = 0;
        for (int i = trim; i < count - trim; ++i) sum += samples[i];
        EstimateMs = sum / (count - 2 * trim);
        // Retain the curve that felt best for typical 125-133 Hz mice.
        // For other sources, spread the motion over their observed interval.
        RampMs = EstimateMs is >= 7.0 and <= 8.7 ? Pump.RampMs : Math.Clamp(EstimateMs, 1.25, 16.7);
        // A small dead band avoids alternating on and off around the target.
        // Already-fast mice stay native. Relearn automatically on a switch.
        bypass = EstimateMs <= outputPeriod * (bypass ? 1.20 : 1.10);
        return !bypass;
    }
}
