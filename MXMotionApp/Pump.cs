using System.Runtime.InteropServices;
using static MXMotion.Win;

namespace MXMotion;

// All motion state and hook dispatch live on one thread. The callback does
// no disk, network, inter-thread waits, app UI, or input injection. The pump
// issues only mouse movement outside of the callback, on a short one-shot timer.
internal sealed class Pump : IDisposable
{
    readonly Thread worker;
    readonly ManualResetEventSlim ready=new(false);
    readonly MouseProc callback;
    readonly Movement movement=new();
    // Low-level mouse events may preserve only the low 32 bits of Extra.
    readonly nuint token=(nuint)(0x4d000000u | (uint)Random.Shared.Next(1,0x1000000));
    uint tid;
    // Requests have unique identities so pending moves cannot outlive a change.
    sealed class Activation(int rate, DragRun? test=null, Activation? restore=null)
    {
        public readonly int Rate=rate;
        public readonly DragRun? Test=test;
        public readonly Activation? Restore=restore;
        public bool Desktop => Test==null || Restore!=null;
    }
    volatile Activation? desired;
    volatile bool active;
    volatile string? fault;
    volatile bool quit;
    Activation? session;
    nint hook,timer;
    Rectangle screen;
    Point committed,previous,issued;
    nint lastWindow;
    double lastPhysical,lastDecision,nextFire,requiredAck;
    bool left,ignoreButtons,haveHotkey,permitted,needAck;
    bool fresh;
    public const double RampMs=7.6;
    public bool Enabled => active && Requested;
    public bool Requested => desired?.Desktop==true;
    public string? Fault => fault;
    public event Action? Changed;
    WheelPause wheel;
    readonly Cadence cadence = new();
    readonly ReportTiming reports = new();
    readonly DragPace pace = new();

    public Pump()
    {
        callback=OnMouse;
        worker=new Thread(Loop){Name="Motion timing",IsBackground=true,Priority=ThreadPriority.AboveNormal};
        worker.Start();
        if(!ready.Wait(2500)) throw new InvalidOperationException("The timing thread could not start.");
        if(timer==0) throw new InvalidOperationException(fault??"The high resolution timer is unavailable.");
    }

    public void Set(bool enabled,int rate)
    {
        fault=null;
        desired=enabled?new Activation(rate):null;
        Signal();
    }

    public bool BeginComparison(DragRun test)
    {
        var current=desired;
        if(current?.Test!=null || quit)return false;
        var replacement=new Activation(test.Rate,test,current);
        if(Interlocked.CompareExchange(ref desired,replacement,current)!=current)return false;
        fault=null;
        Signal();
        return desired==replacement;
    }

    // Only restore if this is still the active test. Turning the app off,
    // pressing the stop hotkey or a processing error always takes precedence.
    public void EndComparison(DragRun test)
    {
        var current=desired;
        if(current?.Test==test && Interlocked.CompareExchange(ref desired,current.Restore,current)==current)
            Signal();
    }
    void Signal()
    {
        if(!PostThreadMessageW(tid,Refresh,0,0))
        {
            desired=null;
            fault="The timing thread is unavailable. Close and reopen MX Motion.";
            Changed?.Invoke();
        }
    }
    public void Dispose()
    {
        desired=null;
        quit=true;
        PostThreadMessageW(tid,ExitLoop,0,0);
        if(worker.Join(1200))ready.Dispose();
    }

    void Fail(string reason)
    {
        fault=reason;
        desired=null;
        PostThreadMessageW(tid,Refresh,0,0);
    }

    void Detach()
    {
        if(hook!=0) { UnhookWindowsHookEx(hook); hook=0; }
        if(haveHotkey) {UnregisterHotKey(0,34);haveHotkey=false;}
        if(timer!=0) CancelWaitableTimer(timer);
        movement.Reset(committed);
        active=false;
        session=null;
        needAck=false;
        fresh=false;
    }

    void Attach(Activation s)
    {
        screen=VirtualScreen;
        if(screen.Width<=1 || screen.Height<=1 || screen.Width>65535 || screen.Height>65535
           || !GetCursorPos(out committed)) { Fail("Could not read the desktop. Motion is off.");return; }
        haveHotkey=RegisterHotKey(0,34,0x4003,0x79); // Ctrl + Alt + F10
        if(!haveHotkey){Fail("Ctrl + Alt + F10 is in use. Motion is off.");return;}
        cadence.Configure(s.Rate);
        wheel=default;
        reports.Configure(s.Rate);
        pace.Reset();
        nextFire=0;
        movement.Reset(committed);
        previous=committed;
        lastWindow=0; lastPhysical=-9999; lastDecision=-9999;
        left=(GetAsyncKeyState(1)&0x8000)!=0;
        ignoreButtons=AuxDown();
        permitted=false;
        session=s;
        hook=SetWindowsHookExW(14,callback,GetModuleHandleW(0),0);
        if(hook==0) { Fail("Windows could not start motion processing. Input is unchanged."); Detach(); }
        else active=true;
    }

    static bool AuxDown() => GetAsyncKeyState(2)<0 || GetAsyncKeyState(4)<0 ||
        GetAsyncKeyState(5)<0 || GetAsyncKeyState(6)<0;

    void Loop()
    {
        try
        {
            tid=GetCurrentThreadId();
            PeekMessageW(out _,0,0,0,0);
            timer=CreateWaitableTimerExW(0,0,2,0x100002);
            if(timer==0) {fault="High resolution timers unavailable. Motion is off.";return;}
            ready.Set();
            while(!quit)
            {
                int guard=0;
                while(++guard<32 && PeekMessageW(out Msg m,0,0,0,1))
                {
                    if(m.Id==ExitLoop || m.Id==0x12) return;
                    if(m.Id==Hotkey && m.Wp==34) desired=null;
                    if(m.Hwnd!=0)DispatchMessageW(ref m);
                }
                if(quit)break;
                var wanted=desired;
                if(wanted!=session)
                {
                    Detach();
                    if(wanted!=null)Attach(wanted);
                    Changed?.Invoke();
                    continue;
                }
                double now=Time.Now;
                var s=session;
                if(s?.Test is { } finished && now>=finished.End)
                {EndComparison(finished);continue;}
                if(needAck && now>requiredAck)
                {Fail("Windows did not confirm the last movement. Motion is off.");continue;}
                if(s!=null && !needAck && movement.Moving && (fresh || now>=nextFire-.035))
                {
                    fresh=false;
                    if(!Emit(s,now))continue;
                    nextFire=cadence.After(now,movement.Paced);
                }
                if(desired!=session || quit)continue;
                double wake=needAck?requiredAck:movement.Moving?nextFire:double.PositiveInfinity;
                if(s?.Test is { } run)wake=Math.Min(wake,run.End);
                if(double.IsFinite(wake))
                {
                    var dt=wake-Time.Now;
                    if(dt<=0)continue;
                    long due=-(long)Math.Max(1,dt*10000);
                    if(!SetWaitableTimer(timer,ref due,0,0,0,false))
                    {Fail("The movement timer failed. Motion is off.");continue;}
                }
                // Wake also for sent messages used by the low-level mouse hook.
                if(MsgWaitForMultipleObjectsEx(1,ref timer,0xffffffff,0x04ff,4)==0xffffffff)
                {Fail("Windows input wait failed. Motion is off.");break;}
            }
        }
        catch(Exception ex){fault="Motion stopped. "+ex.Message;desired=null;}
        finally
        {
            Detach();
            if(timer!=0){CloseHandle(timer);timer=0;}
            ready.Set();
            if(!quit)Changed?.Invoke();
        }
    }

    bool Allowed(double now,nint hwnd)
    {
        if(hwnd==0)return false;
        if(hwnd!=lastWindow || now-lastDecision>85)
        {
            if(lastWindow!=hwnd)
            {
                movement.Reset(committed);lastPhysical=-9999;
            }
            lastWindow=hwnd;
            lastDecision=now;
            var ci=new CursorInfo{Size=Marshal.SizeOf<CursorInfo>()};
            permitted=GetCursorInfo(ref ci) && ci.Flags==1 && GetClipCursor(out var clip) &&
               (clip.Box==screen || (left && clip.Box.Width>=500 && clip.Box.Height>=400));
            if(permitted && hwnd!=GetShellWindow() && !IsZoomed(hwnd))
            {
                var monitor=new Win.Monitor{Size=Marshal.SizeOf<Win.Monitor>()};
                if(GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref monitor) && GetWindowRect(hwnd,out var rect)
                  && rect.Box.Contains(monitor.Screen.Box))permitted=false;
            }
        }
        return permitted;
    }

    void Barrier(Point p)
    {
        pace.Reset();
        previous=committed=p;
        movement.Reset(p);
        lastPhysical=-9999;
        fresh=false;
    }

    // A held movement is useful for only a few milliseconds. Discard it
    // entirely across a pause, a change of mouse button state or a stall.
    internal static bool MayEmit(double age,bool held,bool down) =>
        age >= 0 && age <= 24 && held == down;

    internal static bool IsStale(uint tick, int current) =>
        tick!=0 && unchecked(current - (int)tick)>48;

    // Some wheel utilities issue their own input in bursts. Let Windows
    // handle new motion directly until the last tick has gone quiet.
    internal struct WheelPause
    {
        const double QuietMs=160;
        double until;
        public bool Observe(nuint message,double now)
        {
            if(message is not (MouseWheel or MouseHWheel))return false;
            until=now+QuietMs;
            return true;
        }
        public readonly bool Active(double now) => now<until;
    }

    unsafe nint OnMouse(int code,nuint msg,nint ptr)
    {
        if(code<0 || ptr==0 || session is not Activation s || s!=desired)
            return CallNextHookEx(0,code,msg,ptr);
        double now=Time.Now;
        if(wheel.Observe(msg,now))
            return CallNextHookEx(0,code,msg,ptr);
        try
        {
            ref var e=ref *(MouseMessage*)ptr;
            var m=(int)msg;
            if(m==MouseMove && (uint)e.Extra==(uint)token && (e.Flags&1)!=0)
            {
                bool expected=needAck && e.Pt==issued;
                needAck=false;
                if(!expected)
                {
                    // Windows may clip a drag at a display edge or a window
                    // boundary. Never keep retrying an unreachable pixel.
                    Barrier(e.Pt);
                }
                else
                {
                    previous=committed;
                    committed=e.Pt;
                    movement.Arrived(committed);
                    s.Test?.CountOutput();
                }
            }
            else if(m!=MouseMove)
            {
                // Button ordering and the actual click location always win.
                if(m==LDown || m==LUp)left=m==LDown;
                if(m==RDown || m==MDown || m==XDown)ignoreButtons=true;
                if(m==RUp || m==MUp || m==XUp)ignoreButtons=false;
                Barrier(e.Pt);
            }
            else if((e.Flags&3)!=0 || ((ulong)e.Extra & 0xffffff00UL)==0xff515700UL)
            {
                needAck=false;
                Barrier(e.Pt);
            }
            else if(IsStale(e.Tick,Environment.TickCount))
            {
                // Windows is catching up. Let the original movement through.
                Barrier(e.Pt);
            }
            else if(s.Test is { } run)
            {
                if(!left || now>=run.End || GetForegroundWindow()!=run.Window)Barrier(e.Pt);
                else if(now<run.SwitchAt)
                {
                    run.CountIncoming(now);
                    Barrier(e.Pt);
                }
                else if(Filter(e.Pt,now))return 1;
            }
            else if(Filter(e.Pt,now))return 1;
        }
        catch { Fail("The mouse filter stopped. Windows is handling movement."); }
        return CallNextHookEx(0,code,msg,ptr);
    }

    bool Filter(Point pt,double now)
    {
        // Allow a previously accepted move to finish. Pass subsequent
        // positions straight through, without sampling the slower input
        // cadence as the rate to use when smoothing resumes.
        bool scrolling=wheel.Active(now);
        if(scrolling && !movement.Moving)
        {
            previous=committed;
            committed=pt;
            lastPhysical=-9999;
            fresh=false;
            return false;
        }
        if(ignoreButtons || !Allowed(now,GetForegroundWindow()))
        {Barrier(pt);return false;}
        var dt=now-lastPhysical;
        lastPhysical=now;
        bool interpolate=!scrolling && reports.ShouldInterpolate(dt);
        int steps=0;
        if(interpolate && left && session?.Rate==1000 && DragPace.RealWindow(lastWindow))
            steps=pace.Plan(now,dt,reports.EstimateMs);
        else pace.Reset();
        if(!interpolate && (!movement.Moving || dt>=32))
        {
            movement.Reset(pt);
            previous=committed;
            committed=pt;
            fresh=false;
            return false;
        }
        if(!GetCursorPos(out var os)) {Fail("The pointer position became unavailable. Motion is off.");return false;}
        // During an input callback the synchronous OS cursor query can still
        // reflect an earlier move. Use the sequence of accepted mouse events.
        if(!screen.Contains(pt) || Math.Abs(pt.X-committed.X)>1500 ||
            Math.Abs(pt.Y-committed.Y)>1500 || (os!=previous && Dist(os,committed)>180))
        {
            Barrier(pt);return false;
        }
        int dx=pt.X-committed.X, dy=pt.Y-committed.Y;
        if(!movement.Moving && Math.Max(Math.Abs(dx),Math.Abs(dy))<=2)
        {previous=committed;committed=pt;return false;}
        // When switching to faster input, finish any already accepted
        // displacement with this event, then pass through future moves.
        movement.Move(committed,dx,dy,now,interpolate?reports.RampMs:0,screen,steps);
        fresh=movement.Moving && (!interpolate || now>=nextFire-.035);
        if(movement.Moving)PostThreadMessageW(tid,Refresh,0,0);
        return true;
    }

    static int Dist(Point a,Point b)=>Math.Max(Math.Abs(a.X-b.X),Math.Abs(a.Y-b.Y));
    bool Emit(Activation s,double now)
    {
        if(s!=desired || lastWindow!=GetForegroundWindow() ||
           (s.Test is { } run && (lastWindow!=run.Window || now>=run.End)))
        {movement.Reset(committed);return true;}
        if(!GetCursorPos(out var actual)) {Fail("Pointer unavailable. Motion is off.");return false;}
        if(!MayEmit(now-lastPhysical,left,GetAsyncKeyState(1)<0))
        {Barrier(actual);return true;}
        if(actual!=committed)
        {
            if(actual!=previous && Dist(actual,committed)>3)
            {
                Barrier(actual);return true;
            }
        }
        var p=movement.Next(now);
        if(p==committed) {movement.Arrived(p);return true;}
        if(MonitorFromPoint(p,0)==0) { Barrier(committed);return true; }
        Input input=new(){Mouse=new(){
            X=Pixel(p.X,screen.Left,screen.Width),Y=Pixel(p.Y,screen.Top,screen.Height),
            Flags=InputFlags,Extra=token}};
        // A paced movement may outlast the native move loop if it was
        // cancelled. Drop it even if the left button remains down.
        if(s!=desired || (movement.Paced && (GetAsyncKeyState(1)>=0 ||
            lastWindow!=GetForegroundWindow() || !DragPace.RealWindow(lastWindow))) ||
            (s.Test is { } scoped && (scoped.Window!=GetForegroundWindow() ||
            GetAsyncKeyState(1)>=0 || Time.Now>=scoped.End)))
        {Barrier(actual);return true;}
        issued=p;
        needAck=true;
        requiredAck=now+65;
        if(SendInput(1,ref input,Marshal.SizeOf<Input>())!=1)
        {
            needAck=false;
            Fail("Windows blocked an intermediate move. Motion is off.");
            return false;
        }
        return true;
    }
}
