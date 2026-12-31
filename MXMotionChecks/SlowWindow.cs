using System.Diagnostics;

namespace MXMotion;

// Model a receiving window that can only handle one move every few ms.
// This is a pressure test using a real local WinForms message loop with a
// controlled delivery model. No SendInput, user mouse changes or UI automation.
internal static class SlowWindow
{
    internal static void Run()
    {
        using var view = new Form {ShowInTaskbar=false, Opacity=0, FormBorderStyle=FormBorderStyle.None,
            StartPosition=FormStartPosition.Manual, Bounds=new Rectangle(40,40,190,110)};
        _=view.Handle;
        long all=0, latest=0;
        var runner=new Thread(() =>
        {
            try
            {
                all=Exercise(view,true);
                latest=Exercise(view,(Win.InputFlags & 0x2000)!=0);
            }
            finally { view.BeginInvoke((Action)Application.ExitThread); }
        }){IsBackground=true};
        runner.Start();
        Application.Run();
        runner.Join();
        if (all<600 || latest>180 || latest<0) throw new InvalidOperationException("slow window guard");
    }

    static long Exercise(Form view,bool queueAll)
    {
        const int count=500;
        int handled=0, pending=0, latest=0, observed=0, highWater=0;
        long ended=0;
        using var done=new ManualResetEventSlim();
        var watch=Stopwatch.StartNew();
        void Apply(int i)
        {
            if(!queueAll) { Interlocked.Exchange(ref pending,0); i=Volatile.Read(ref latest); }
            else Interlocked.Decrement(ref pending);
            // Simulate an expensive receiver. The window stays invisible.
            view.Location=new Point(80+(int)(45*Math.Sin(i*.069)),80);
            Thread.Sleep(4);
            handled++;
            observed=i;
        }
        for(int i=1;i<=count;i++)
        {
            while(watch.Elapsed.TotalMilliseconds<i) Thread.Sleep(1);
            Volatile.Write(ref latest,i);
            if(queueAll) Interlocked.Increment(ref pending);
            else if(Interlocked.Exchange(ref pending,1)!=0)continue;
            highWater=Math.Max(highWater,Volatile.Read(ref pending));
            var sample=i;
            view.BeginInvoke((Action)(()=>Apply(sample)));
        }
        long released=watch.ElapsedMilliseconds;
        view.BeginInvoke((Action)(()=>{ended=watch.ElapsedMilliseconds;done.Set();}));
        if(!done.Wait(20000) || observed!=count)throw new Exception("no terminal position");
        Console.WriteLine($"{(queueAll?"all":"latest")} | {count} offers | {handled} handled | max {highWater} pending | last {observed} | simulated release delay {ended-released} ms");
        return ended-released;
    }
}
