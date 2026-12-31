using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace MXMotion;

internal static class Time
{
    public static readonly double MillisPerTick = 1000.0 / Stopwatch.Frequency;
    public static double Now
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Stopwatch.GetTimestamp()*MillisPerTick;
    }
}

// Causal, finite-duration interpolation. Every move is based only on already
// measured displacement. The target is an integer desktop pixel independent of
// the rounded intermediate positions. This avoids losing fractional pixels.
internal sealed class Movement
{
    public bool CoverLateReport {get;init;} = true;
    public Point Target {get; private set;}
    public Point Anchor {get; private set;}
    public double Start {get; private set;}
    public double End {get; private set;}
    public bool Moving {get; private set;}
    int ticks, sent;
    public bool Paced => ticks>0;
    public void Reset(Point p) { Anchor=Target=p; Moving=false; Start=End=0; ticks=sent=0; }

    public void Move(Point current, int dx, int dy, double now, double ramp, Rectangle bounds, int steps=0)
    {
        var origin = Moving ? Target : current;
        Target=new Point(Math.Clamp(origin.X+dx,bounds.Left,bounds.Right-1),
                         Math.Clamp(origin.Y+dy,bounds.Top,bounds.Bottom-1));
        Anchor=current;
        int max=Math.Max(Math.Abs(Target.X-current.X), Math.Abs(Target.Y-current.Y));
        Moving=max!=0;
        ticks=max>2?steps:0;
        sent=0;
        if(ticks>0)
        {
            Start=now;
            // Keep normal travel through the first ten ticks. Only when a
            // subsequent report fails to arrive, distribute the few remaining
            // measured pixels over a short tail. No guessed positions.
            End=now+ticks+(CoverLateReport?Math.Clamp((ticks-12)*2,0,6):0);
            return;
        }
        // Make a small fraction available immediately. The typical last
        // step arrives shortly before the next 7.5 ms movement report.
        double duration = max<=2 ? 0 : ramp;
        Start=now-Math.Min(1.05,duration*.23);
        End=Start+duration;
    }

    public Point At(double now)
    {
        if(!Moving || now>=End) return Target;
        var elapsed=now-Start;
        var amount=ticks>10 && End-Start>ticks+.5 ?
            (elapsed<=10?Math.Max(0,elapsed)/ticks:
                (10+(ticks-10)*(elapsed-10)/(End-Start-10))/ticks)
            :Math.Clamp(elapsed/(End-Start),0,1);
        return new Point(Anchor.X+(int)Math.Round((Target.X-Anchor.X)*amount,MidpointRounding.AwayFromZero),
                         Anchor.Y+(int)Math.Round((Target.Y-Anchor.Y)*amount,MidpointRounding.AwayFromZero));
    }
    public void Arrived(Point p)
    {
        if(p==Target) Moving=false;
    }

    // Quantize fractions against the ideal clock, so OS timer jitter alone
    // doesn't yield a repeat followed by a two-pixel jump. Skip missed steps.
    public Point Next(double now)
    {
        if(ticks==0)return At(now);
        sent=Math.Min((int)Math.Round(End-Start),Math.Max(sent+1,(int)(now-Start+.12)));
        return At(Start+sent);
    }
}
