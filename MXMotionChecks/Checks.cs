using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MXMotion;

internal static class Checks
{
    static void Require(bool pass, string detail)
    {
        if (!pass) throw new InvalidOperationException(detail);
    }
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            ApplicationConfiguration.Initialize();
            if (args is ["--hooks"]) { HookTransitions(); return 0; }
            if (args is ["--bench"]) { Benchmark.Run(); return 0; }
            if (args is ["--replay",var path]) { Replay.Run(path); return 0; }
            if (args is ["--slow-window"]) { SlowWindow.Run(); return 0; }
            CheckMotion();
            CheckRegularDrag();
            CheckDelivery();
            CheckWheelRouting();
            CheckReportTiming();
            CheckScore();
            CheckPrefs();
            if (args is ["--preview", var directory]) Render(directory);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static void CheckRegularDrag()
    {
        var motion=new Movement();
        var pacing=new DragPace();
        var clock=new Cadence();
        clock.Configure(1000);
        var screen=new Rectangle(0,0,3840,2160);
        var point=new Point(1000,1000);
        var total=point;
        double t=30000;
        motion.Reset(point);
        var rng=new Random(112334);
        for(int i=0;i<90000;i++)
        {
            double dt=i%6==2?15:7.5;
            int n=pacing.Plan(t,dt,7.5);
            if(i>6)Require(n==15,"signal gaps engage extra coverage");
            int dx=rng.Next(-50,51),dy=rng.Next(-50,51);
            total=new(Math.Clamp(total.X+dx,0,3839),Math.Clamp(total.Y+dy,0,2159));
            motion.Move(point,dx,dy,t,7.6,screen,n);
            Require(motion.Target==total,"paced displacement is exact");
            for(double stamp=t+.05;stamp<t+dt&&motion.Moving;)
            {
                var next=motion.Next(stamp);
                Require(next.X>=Math.Min(point.X,total.X)&&next.X<=Math.Max(point.X,total.X)
                    && next.Y>=Math.Min(point.Y,total.Y)&&next.Y<=Math.Max(point.Y,total.Y),"paced monotonic");
                motion.Arrived(next);point=next;
                double due=clock.After(stamp,true);
                Require(due-stamp>=.3699,"minimum scheduled spacing");
                stamp=due+rng.NextDouble()*.5;
            }
            if(i%100==0)
            {
                motion.Reset(point);
                total=point;
                Require(motion.Next(t+15000)==point&&!motion.Moving,"release stops all movement");
            }
            t+=dt;
        }
        for(int i=0;i<200;i++)t+=7.5;
        Require(pacing.Plan(t,7.5,7.5)==8,"clean signal returns to short interval");
        Require(pacing.Plan(t+70,70,7.5)==0,"pause resets");
        Require(pacing.Plan(t+80,1,1)==0,"fast source excluded");
        Require((Win.InputFlags & 0x2000)==0,"slow windows can merge");
        Console.WriteLine("PASS 90,000 paced reports, lost packets, recovery, exact endpoints, cancellation.");
    }

    static void CheckMotion()
    {
        Require(Marshal.SizeOf<Win.Input>()==40 && Marshal.SizeOf<Win.MouseMessage>()==32 &&
                Marshal.SizeOf<Win.Msg>()==48 && Marshal.SizeOf<Win.WindowPos>()==40, "native structure sizes");
        foreach(int length in new[]{1080,1920,2560,3440,3840,5120,5760,7680,8192,12288})
        {
            for(int x=-1920;x<length-1920;x++)
                Require((long)Win.Pixel(x,-1920,length)*length/65536-1920==x, "coordinate round trip");
        }
        var rng=new Random(29);
        var bounds=new Rectangle(-1920,-2160,5760,4320);
        foreach(int rate in Cadence.Choices)
        {
            var current=new Point(1200,0);
            var motion=new Movement();
            var cadence=new Cadence();
            cadence.Configure(rate);
            motion.Reset(current);
            Point total=current;
            double t=0, q=0;
            for(int i=0;i<100000;i++)
            {
                int x=rng.Next(-120,121), y=rng.Next(-120,121);
                total=new(Math.Clamp(total.X+x,bounds.Left,bounds.Right-1),Math.Clamp(total.Y+y,bounds.Top,bounds.Bottom-1));
                motion.Move(current,x,y,t,Pump.RampMs,bounds);
                Require(motion.Target==total,"drift");
                double stop=t+rng.NextDouble()*16;
                for(q=Math.Max(t,q);q<stop;)
                {
                    var next=motion.At(q);
                    Require(next.X>=Math.Min(current.X,total.X) && next.X<=Math.Max(current.X,total.X)
                       && next.Y>=Math.Min(current.Y,total.Y) && next.Y<=Math.Max(current.Y,total.Y),"overshoot");
                    current=next;
                    motion.Arrived(current);
                    var due=cadence.After(q);
                    Require(due-q>=.519*1000d/rate,"timer burst");
                    q=due+rng.NextDouble()*.16;
                }
                Require(motion.At(t+15)==total,"did not settle");
                if(i%271==0) {motion.Reset(current);total=current;Require(!motion.Moving,"release");}
                t=stop;
            }
        }
        Console.WriteLine("PASS 400,000 moves, endpoints, no overshoot, no catch-up bursts, pixel round trips.");
    }
    static void CheckDelivery()
    {
        Require((Win.InputFlags & 0x2000)==0, "Windows may coalesce movement");
        Require(Win.InputFlags == 0xC001, "movement-only absolute virtual-desktop input");
        Require(Pump.MayEmit(8,true,true) && Pump.MayEmit(9,false,false),"current movement");
        Require(!Pump.MayEmit(0,true,false) && !Pump.MayEmit(0,false,true),"button transition invalidates pending movement");
        Require(!Pump.MayEmit(25,true,true) && !Pump.MayEmit(5800,true,true),"old output expires");
        Require(Pump.IsStale(70,200) && !Pump.IsStale(1000,999) && !Pump.IsStale(0,500),"stale inputs");
        Require(!Pump.IsStale(0xfffffffau,6) && Pump.IsStale(0xffffff00u,12),"tick rollover");
        Console.WriteLine("PASS movepoint delivery, button release, backlog expiry and clock wraparound.");
    }
    static void CheckWheelRouting()
    {
        // Use the Windows message IDs independently of the production constants.
        Pump.WheelPause pause=default;
        Require(!pause.Active(0),"unexpected pause on startup");
        Require(pause.Observe(0x020A,1000) && pause.Active(1000),"vertical wheel");
        for(int i=1;i<=60;i++)
        {
            double now=1000+i*15;
            Require(pause.Active(now),"smoothing restarted during a spin");
            Require(pause.Observe(0x020A,now),"missed repeated wheel events");
        }
        Require(pause.Observe(0x020E,2000) && pause.Active(2061),"horizontal wheel extension");
        foreach (nuint message in new nuint[]{0x200,0x201,0x202,0x204,0x205,0x207,0x208,0x20B,0x20C})
            Require(!pause.Observe(message,2150), "move or button skipped");
        Require(pause.Active(2159.99) && !pause.Active(2160),"wheel pause duration");
        Console.WriteLine("PASS wheel burst, both axes, button routing, automatic resume after 160 ms.");
    }

    static void CheckReportTiming()
    {
        var t = new ReportTiming();
        var rng = new Random(118);
        foreach (int target in Cadence.Choices)
        {
            t.Configure(target);
            foreach (var source in new[]{60,90,125,133,250,500,750,1000,2000,8000,125})
            {
                double gap = 1000d / source;
                int interpolated = 0;
                for (int i=0;i<1010;++i)
                {
                    double dt = gap * (1 + (rng.NextDouble()-.5)*.1);
                    if(i%47==38) dt*=1.8;
                    if(i%47==39) dt*=.2;
                    if (t.ShouldInterpolate(dt) && i>=10) interpolated++;
                    if(i>=10 && source is 125 or 133)
                        Require(t.RampMs==7.6,"original curve");
                }
                Require(interpolated==(source<target?1000:0), $"mode for {source} → {target}, {interpolated}");
            }
            Require(!t.ShouldInterpolate(70) && t.EstimateMs==0, "reset on pause");
        }
        Console.WriteLine("PASS adaptive timing at 60–8,000 reports/s, jitter pairs, mouse changes, pauses and fast pass-through.");
    }
    static void CheckScore()
    {
        var run = new DragRun(0, 1000, 346.7);
        Require(Math.Abs(run.End - run.Start - 7000)<.0001, "length");
        for (double t=run.Start;t<run.SwitchAt;t+=8) { run.CountWindowMove(t); run.CountIncoming(t); }
        Require(run.IncomingRate==125, "incoming movement estimate");
        for (double t=run.SwitchAt;t<run.End;t+=1) run.CountWindowMove(t);
        for (double t=run.End;t<run.End+500;t+=5) run.CountWindowMove(t);
        Require(run.Normal.Enough && run.Smoothed.Enough && Math.Abs(run.Normal.Rate - 125)<.01 &&
            Math.Abs(run.Smoothed.Rate - 1000)<.01 && run.Normal.Median()==8 && run.Smoothed.Median()==1,"score");
        Require(!(new WindowMetrics()).Enough, "empty stats");
        Require(new CpuStamp(0,0).PercentUntil(new(3500,3500*Environment.ProcessorCount))==100,"CPU normalization");
        var baseline=new CpuStamp(100,240);
        var middle=new CpuStamp(3600,240+35*Environment.ProcessorCount);
        var finish=new CpuStamp(7100,240+105*Environment.ProcessorCount);
        Require(baseline.PercentUntil(middle)==1 && middle.PercentUntil(finish)==2, "CPU per half");
        Require(new CpuStamp(0,0).PercentUntil(new(300,200))==null,"incomplete CPU");
        Console.WriteLine("PASS 7.0 s split, 3.5 seconds per phase, synthetic score and CPU normalization.");
    }
    static void CheckPrefs()
    {
        string temp = Path.Combine(Path.GetTempPath(), "MX Checks " + Guid.NewGuid().ToString("N"));
        string path = Environment.ProcessPath!;
        var prefs = new Preferences(path, temp, Path.Combine(temp,"Startup"),Path.Combine(temp,"Apps"));
        var alt = new Preferences(Path.Combine(temp,"different.exe"),temp,Path.Combine(temp,"Startup"),Path.Combine(temp,"Apps"));
        Require(prefs.ReadRate()==1000 && !prefs.StartsWithWindows, "fresh install");
        foreach (var value in Cadence.Choices)
        {
            prefs.SaveRate(value);
            Require(prefs.ReadRate()==value,"rate persistence");
        }
        File.WriteAllText(Path.Combine(temp,"rate.txt"),"garbage");
        Require(prefs.ReadRate()==1000,"invalid file");
        prefs.AddToStartMenu();
        prefs.SetStartup(true);
        prefs.SetStartup(true);
        Require(prefs.StartsWithWindows && !alt.StartsWithWindows,"sign-in target");
        bool blocked=false;
        try { alt.SetStartup(false); } catch (IOException) { blocked=true; }
        Require(blocked && prefs.StartsWithWindows, "protect different shortcut");
        prefs.SetStartup(false);
        Require(!prefs.StartsWithWindows && File.Exists(Path.Combine(temp,"Apps","MX Motion.lnk")), "independent shortcuts");
        prefs.SetStartup(true);
        Require(prefs.StartsWithWindows, "startup re-enable");
        prefs.SetStartup(false);
        prefs.RemoveStartMenuEntry();
        File.Delete(Path.Combine(temp,"rate.txt"));
        Directory.Delete(Path.Combine(temp,"Apps"));
        Directory.Delete(Path.Combine(temp,"Startup"));
        Directory.Delete(temp);
        Console.WriteLine("PASS rate preferences, sign-in toggle, independent menu shortcut, unrelated link protected.");
    }

    static void HookTransitions()
    {
        using var p = new Pump();
        using var change = new AutoResetEvent(false);
        p.Changed+=()=>change.Set();
        void Wait(bool expected)
        {
            Require(change.WaitOne(1500), "activation timeout");
            Require(p.Fault==null && p.Enabled==expected, p.Fault??"unexpected state");
        }
        foreach(bool on in new[]{false,true})
        {
            if (on) { p.Set(true,1000); Wait(true); }
            foreach(int rate in Cadence.Choices)
            {
                var trial=new DragRun(0,rate,Time.Now);
                Require(p.BeginComparison(trial),"start trial");
                Wait(on);
                p.EndComparison(trial);
                Wait(on);
            }
            var expiring=new DragRun(0,1000,Time.Now - DragRun.Duration + 200);
            Require(p.BeginComparison(expiring),"start expiration");
            Wait(on);
            Wait(on);
        }
        var interrupt = new DragRun(0,500,Time.Now);
        Require(p.BeginComparison(interrupt),"start interrupt"); Wait(true);
        p.Set(false,1000);
        Wait(false);
        p.EndComparison(interrupt);
        Require(!p.Requested && !p.Enabled,"stop wins");
        Console.WriteLine("PASS actual attach/detach, early release, automatic restoration, explicit Off wins.");
    }

    // Exercise only this build's form classes, without sending mouse input.
    static nint DispatchToControl(Control control,int msg,nint lp=0)
    {
        var method=control.GetType().GetMethod("WndProc",BindingFlags.Instance|BindingFlags.NonPublic)!;
        object[] args = [ Message.Create(control.Handle,msg,0,lp) ];
        method.Invoke(control,args);
        return ((Message)args[0]).Result;
    }
    static void CheckSurface(ComparisonWindow view)
    {
        const int hit=0x84;
        static nint HitPoint(Point p) => (p.X & 65535) | (p.Y << 16);
        var labels=view.Controls.OfType<Label>().ToArray();
        Require(labels.Length>=14,"comparison labels");
        foreach(var label in labels)
        {
            var position=HitPoint(label.PointToScreen(new Point(label.Width/2,label.Height/2)));
            Require(DispatchToControl(label,hit,position)==-1,"text passes drag through");
            Require(DispatchToControl(view,hit,position)==2,"window text accepts drag");
            var size=TextRenderer.MeasureText(label.Text,label.Font,new Size(label.Width,1000),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            Require(size.Height<=label.Height && size.Width<=label.Width,"label fit: "+label.Text);
        }
        Require(DispatchToControl(view,hit,HitPoint(view.PointToScreen(new Point(3,4))))==2,"empty area accepts drag");
        var previous=labels.Select(x=>x.Text).ToArray();
        DispatchToControl(view,Win.EnterSizeMove);
        DispatchToControl(view,Win.ExitSizeMove);
        Require(previous.SequenceEqual(labels.Select(x=>x.Text)), "single click preserves results");
    }

    static void Render(string dir)
    {
        Directory.CreateDirectory(dir);
        using var icon = new Icon("../MXMotionApp/Motion.ico",32,32);
        void Save(Form f,string name)
        {
            f.ShowInTaskbar=false;
            f.Opacity=0;
            _=f.Handle;
            f.Show();
            f.PerformLayout();
            f.Update();
            if(f is ComparisonWindow view) CheckSurface(view);
            if(f is MotionWindow main)
            {
                Require(main.Slider.Visible && main.Readout.Visible && main.Slider.CanSelect,
                    "permanent, keyboard-accessible slider");
                Require(main.Controls.OfType<Button>().Count()==1, "no dropdown button");
                var rateHint=main.Controls.OfType<Label>().Single(label=>label.Text.Contains("generated movement"));
                var scrollHint=main.Controls.OfType<Label>().Single(label=>label.Text.Contains("scroll wheel"));
                Require(scrollHint.Top>rateHint.Bottom, "space between hints");
                foreach(var hint in new[]{rateHint,scrollHint})
                {
                    var size=hint.GetPreferredSize(Size.Empty);
                    Require(hint.Visible && size.Width<=hint.Width && size.Height<=hint.Height &&
                        hint.Top>=main.Slider.Bottom && hint.Bottom<main.Compare.Top, "hint fits");
                }
            }
            using var b=new Bitmap(f.Width,f.Height);
            f.DrawToBitmap(b,new Rectangle(0,0,f.Width,f.Height));
            b.Save(Path.Combine(dir,name+".png"),ImageFormat.Png);
            f.Hide();
            Console.WriteLine(name+" "+f.DeviceDpi+"dpi "+f.Size);
        }
        using var c = new MotionWindow(icon);
        c.Smoothing.Checked = c.Startup.Checked = true;
        Save(c,"controls");
        Require(!c.Readout.TabStop && c.Readout.AccessibleRole==AccessibleRole.StaticText,"static readout");
        Require(c.Readout.ValueText=="1,000 Hz","initial label");
        var sz=c.ClientSize;
        foreach (int rate in Cadence.Choices)
        {
            c.Slider.SetRate(rate);
            Require(c.Readout.ValueText==Draw.Number(rate)+" Hz" && c.ClientSize==sz,"static slider");
        }
        c.Smoothing.Checked = false;
        c.Slider.SetRate(500);
        Require(c.Readout.ValueText=="500 Hz","readout changes");
        Save(c,"slider");
        using var pump = new Pump();
        using var f = new ComparisonWindow(icon,pump,()=>1000);
        Save(f,"compare");
        Require(f.Controls.OfType<Label>().Any(x=>x.Text=="MX Motion CPU usage"),"explicit CPU label");
        Require(!f.Text.Contains("title bar",StringComparison.OrdinalIgnoreCase) &&
           f.Controls.OfType<Label>().All(x=>!x.Text.Contains("title bar",StringComparison.OrdinalIgnoreCase)),"window wording");
        var trial=new DragRun(0,1000,0);
        for (double t=trial.Start;t<trial.SwitchAt;t+=7.5) { trial.CountWindowMove(t); trial.CountIncoming(t); }
        for (double t=trial.SwitchAt;t<trial.End;t+=1.1) {trial.CountWindowMove(t);trial.CountOutput();}
        f.ShowResults(trial,new(0,0),new(3500,20),new(7000,185));
        Save(f,"sample");
        Console.WriteLine("PASS always-visible slider, all labels fit, drag over labels and empty space, click preserves results.");
    }
}

