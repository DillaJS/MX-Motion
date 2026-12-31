namespace MXMotion;

// A target is the frequency of the desktop movement stream, including any
// interpolated steps. The device keeps its own radio and sensor timings.
internal sealed class Cadence
{
    public const int DefaultRate = 1000;
    public static ReadOnlySpan<int> Choices => [250, 500, 750, 1000];

    double period;
    double due;

    public static bool Supported(int rate) => Choices.Contains(rate);

    public void Configure(int rate)
    {
        period = 1000d / (Supported(rate) ? rate : DefaultRate);
        due = double.NegativeInfinity;
    }

    // Keep an ideal timeline and request the timer 0.34 ms early to allow
    // for normal Windows timer delivery overhead. At 1,000 this begins with
    // the original 0.66 ms wait. Never spin or burst to catch up after a stall.
    public double After(double now,bool paced=false)
    {
        double next = due + period;
        if(paced&&period==1)
        {
            due=next<now-.22?now+1:next;
            return Math.Max(now+.37,due-.38);
        }
        due = next < now + period * .28 ? now + period : next;
        return Math.Max(now + period * .52, due - .34);
    }
}
