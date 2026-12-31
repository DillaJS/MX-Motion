using System.Diagnostics;
namespace MXMotion;

// Exercise the production timing and interpolation code on this PC, with the
// input and output mocked. Never send movement or click on the user's desktop.
internal static class Benchmark
{
    public static void Run()
    {
        using var process = Process.GetCurrentProcess();
        nint timer = Win.CreateWaitableTimerExW(0,0,2,0x100002);
        if(timer==0)throw new InvalidOperationException("Timer unavailable");
        try
        {
            var bounds = new Rectangle(0,0,3840,2160);
            var m = new Movement();
            var c = new Cadence();
            var source = new ReportTiming();
            var pace = new DragPace();
            foreach (int mode in new[]{1,3,5,1,3,5})
            {
                int hz=1000;
                pace.Reset();
                var pt = new Point(900,900);
                m.Reset(pt); c.Configure(hz); source.Configure(hz);
                double last = -9999;
                var gaps=new List<double>();double prior=0; var start = Time.Now;
                double input = start, output = 0;
                double cpu = process.TotalProcessorTime.TotalMilliseconds;
                int reports=0, steps=0, wakes=0;
                while (Time.Now-start < 2500)
                {
                    double now = Time.Now;
                    if(now>=input)
                    {
                        // Continuous 40-pixel sweeps roughly 133 times a second.
                        if (now-input>7.5) input=now;
                        if (source.ShouldInterpolate(now-last))
                            {
                            var ticks=mode%2==1?pace.Plan(now,now-last,source.EstimateMs):0;
                            var magnitude=mode==2||mode==3?12:40;
                            m.Move(pt,reports%80<40?magnitude:-magnitude,0,now,source.RampMs,bounds,ticks);
                        }
                        last = now;
                        reports++; input+=mode>=2&&reports%5==0?15:7.5;
                    }
                    if (m.Moving && now >= output-.035)
                    {
                        Point next = m.Next(now);
                        if (next != pt)
                        {
                            _=Win.Pixel(next.X,0,bounds.Width);
                            _=Win.Pixel(next.Y,0,bounds.Height);
                            pt=next;
                            steps++; if(prior>0)gaps.Add(now-prior);prior=now;
                        }
                        m.Arrived(pt);
                        output=c.After(now,m.Paced);
                    }
                    double delta = (m.Moving ? Math.Min(input,output) : input) - Time.Now;
                    if(delta<=0) continue;
                    long due = -(long)Math.Max(1,delta*10000);
                    if(!Win.SetWaitableTimer(timer,ref due,0,0,0,false)) throw new Exception("wait");
                    if(Win.MsgWaitForMultipleObjectsEx(1,ref timer,0xffffffff,0x04ff,4)==0xffffffff)
                        throw new Exception("wait failed");
                    while(Win.PeekMessageW(out var msg,0,0,0,1))Win.DispatchMessageW(ref msg);
                    wakes++;
                }
                double elapsed=Time.Now-start;
                double used=process.TotalProcessorTime.TotalMilliseconds-cpu;
                gaps.Sort(); Console.Write($"p05/50/95 = {gaps[gaps.Count/20]:F2} / {gaps[gaps.Count/2]:F2} / {gaps[gaps.Count*19/20]:F2} | ");Console.WriteLine($"mode {mode} target {hz} | source {reports*1000d/elapsed:F1} | steps {steps*1000d/elapsed:F1} | wakes {wakes*1000d/elapsed:F1}/s | {used:F2} ms CPU in {elapsed:F1} ms | one core {100*used/elapsed:F2}% | total {100*used/elapsed/Environment.ProcessorCount:F3}%");
            }
        }
        finally{Win.CloseHandle(timer);}
    }
}
