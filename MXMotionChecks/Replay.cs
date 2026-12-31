using System.Diagnostics;
using System.Text.Json;

namespace MXMotion;

// Local, clocked replays of the measured displacements. NO mouse hook,
// no window manipulation, no SendInput, and no replay of button events.
internal static class Replay
{
    public static void Run(string path)
    {
        using var input=JsonDocument.Parse(File.ReadAllText(path));
        double[][] trace=input.RootElement.GetProperty("actualInput").Deserialize<double[][]>()!;
        if(trace.Length<100 || trace.Any(v=>v.Length!=3 || v[0]<0 || v[0]>5000))throw new InvalidDataException();
        var timer=Win.CreateWaitableTimerExW(0,0,2,0x100002);
        if(timer==0)throw new InvalidOperationException();
        try
        {
            Thread.CurrentThread.Priority=ThreadPriority.AboveNormal;
            foreach(int variant in new[]{0,1,2,2,1,0})
            {
                var frame=new Movement { CoverLateReport=variant==2 };
                var clock=new Cadence();
                var timing=new ReportTiming();
                var pace=new DragPace();
                timing.Configure(1000);clock.Configure(1000);
                var box=new Rectangle(0,0,16384,16384);
                var point=new Point(8192,8192);
                frame.Reset(point);
                var moves=new List<double>(5600);
                double prior=-9999,wake=0;
                int index=0,off=0,shorter=0,longer=0;
                using var process=Process.GetCurrentProcess();
                var startCpu=process.TotalProcessorTime.TotalMilliseconds;
                double start=Time.Now;
                while(Time.Now-start<5000)
                {
                    double now=Time.Now;
                    if(index<trace.Length&&now>=start+trace[index][0])
                    {
                        double gap=now-prior;
                        prior=now;
                        bool smooth=timing.ShouldInterpolate(gap);
                        int tick=variant==0||!smooth?0:pace.Plan(now,gap,timing.EstimateMs);
                        if(tick==0)off++;else if(tick==8)shorter++;else longer++;
                        int dx=(int)trace[index][1],dy=(int)trace[index][2];
                        if(!smooth || (!frame.Moving && Math.Max(Math.Abs(dx),Math.Abs(dy))<=2))
                        {
                            point=new Point(point.X+dx,point.Y+dy);frame.Reset(point);
                            if(dx!=0||dy!=0)moves.Add(now-start);
                        }
                        else frame.Move(point,dx,dy,now,timing.RampMs,box,tick);
                        index++;
                    }
                    if(frame.Moving && now>=wake-.035)
                    {
                        var dest=frame.Next(now);
                        if(point!=dest){moves.Add(now-start);point=dest;}
                        frame.Arrived(point);
                        wake=clock.After(now,frame.Paced);
                    }
                    double next=start+(index<trace.Length?trace[index][0]:5000);
                    if(frame.Moving)next=Math.Min(next,wake);
                    double delta=next-Time.Now;
                    if(delta<=0)continue;
                    long due=-(long)Math.Max(1,delta*10000);
                    if(!Win.SetWaitableTimer(timer,ref due,0,0,0,false) ||
                        Win.MsgWaitForMultipleObjectsEx(1,ref timer,0xffffffff,0x04ff,4)==0xffffffff)throw new Exception("Timer");
                    while(Win.PeekMessageW(out var msg,0,0,0,1))Win.DispatchMessageW(ref msg);
                }
                double cpu=(process.TotalProcessorTime.TotalMilliseconds-startCpu)/50/Environment.ProcessorCount;
                var dt=moves.Skip(1).Zip(moves,(b,a)=>b-a).Order().ToArray();
                Console.WriteLine($"{variant} | source {index} | clock {off}/{shorter}/{longer} | moves/s {moves.Count/5d:F1} | gaps {dt.Count(x=>x>1000d/240)} | p95 {dt[(int)(dt.Length*.95)]:F2} | p99 {dt[(int)(dt.Length*.99)]:F2} ms | CPU {cpu:F2}%");
            }
        }
        finally { Win.CloseHandle(timer); }
    }
}
