using System.Diagnostics;

namespace MXMotion;

// Only the comparison window measures movement. All timings are transient.
// Window moves and the mouse's hardware reporting rate are different things.
internal sealed class DragRun(nint window, int rate, double start)
{
    internal const double Half = 3500, Duration = Half * 2;
    public readonly nint Window = window;
    public readonly int Rate = rate;
    public readonly double Start = start;
    public double SwitchAt => Start + Half;
    public double End => Start + Duration;
    public readonly WindowMetrics Normal = new(), Smoothed = new();
    int generated;
    double lastIncoming = -1, inputMs;
    int intervals;
    public void CountIncoming(double now)
    {
        double gap = now - lastIncoming;
        if (lastIncoming >= 0 && gap > 0 && gap < 32)
        {
            inputMs += gap;
            Volatile.Write(ref intervals, intervals + 1);
        }
        lastIncoming = now;
    }
    public int IncomingRate
    {
        get
        {
            int n = Volatile.Read(ref intervals);
            return n >= 40 && inputMs > 750 ? (int)Math.Round(n * 1000d / inputMs) : 0;
        }
    }
    public int Generated => Volatile.Read(ref generated);
    public void CountOutput() => Interlocked.Increment(ref generated);

    public void CountWindowMove(double now)
    {
        if (now >= Start && now < End)
            (now < SwitchAt ? Normal : Smoothed).Mark(now);
    }
}

internal sealed class WindowMetrics
{
    // Bound memory use, even for high-rate hardware. No coordinates are stored.
    readonly double[] gaps = new double[32768];
    int used;
    double last = -1, active;
    public void Mark(double time)
    {
        double gap = time - last;
        if (last >= 0 && gap > 0 && gap < 35 && used < gaps.Length)
        {
            gaps[used++] = gap;
            active += gap;
        }
        last = time;
    }
    public bool Enough => used >= 80 && active >= DragRun.Half * 0.55;
    public double Rate => active > 0 ? used * 1000d / active : 0;
    public double Median()
    {
        if (used == 0) return 0;
        var ordered = gaps.AsSpan(0, used).ToArray();
        Array.Sort(ordered);
        return (ordered[used / 2] + ordered[(used - 1) / 2]) * .5;
    }
}

internal readonly record struct CpuStamp(double ClockMs, double CpuMs)
{
    public static CpuStamp Read()
    {
        using var app = Process.GetCurrentProcess();
        return new(Time.Now, app.TotalProcessorTime.TotalMilliseconds);
    }

    public double? PercentUntil(CpuStamp end)
    {
        var elapsed = end.ClockMs - ClockMs;
        if (Math.Abs(elapsed - DragRun.Half) > 500 || end.CpuMs < CpuMs) return null;
        return (end.CpuMs - CpuMs) * 100 / (elapsed * Environment.ProcessorCount);
    }
}
