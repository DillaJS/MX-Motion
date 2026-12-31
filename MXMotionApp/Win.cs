using System.Runtime.InteropServices;

namespace MXMotion;

internal static class Win
{
    internal const int MouseMove=0x200, LDown=0x201,LUp=0x202,
        RDown=0x204,RUp=0x205,MDown=0x207,MUp=0x208,XDown=0x20B,XUp=0x20C;
    internal const nuint MouseWheel=0x020A, MouseHWheel=0x020E;
    internal const int ExitLoop=0x8002,Refresh=0x8001,Hotkey=0x312,ExitSizeMove=0x232,
        EnterSizeMove=0x231,WindowPosChanged=0x47;
    // Let the receiving window skip superseded positions when it is busy.
    // MOVE_NOCOALESCE (0x2000) can leave hundreds of stale drag messages
    // in front of the real button-up event. Never request it, even in tests.
    internal const uint InputFlags=0x0001 | 0x4000 | 0x8000;
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseMessage
    {
        public Point Pt;
        public uint Data,Flags,Tick;
        public nuint Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int X,Y;
        public uint MouseData,Flags,Tick;
        public nuint Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Input { public uint Type; public MouseInput Mouse; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Msg
    {
        public nint Hwnd;
        public uint Id;
        public nuint Wp;
        public nint Lp;
        public uint Tick;
        public Point Pos;
        public uint Private;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Bounds
    {
        public int L,T,R,B;
        public Rectangle Box => Rectangle.FromLTRB(L,T,R,B);
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Monitor { public int Size; public Bounds Screen,Working; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct CursorInfo { public int Size; public uint Flags; public nint Cursor; public Point Pt; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowPos { public nint Hwnd,After; public int X,Y,Width,Height; public uint Flags; }
    internal delegate nint MouseProc(int code,nuint msg,nint data);

    [DllImport("user32.dll",SetLastError=true)] internal static extern nint SetWindowsHookExW(int kind,MouseProc callback,nint module,uint thread);
    [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] internal static extern nint CallNextHookEx(nint hook,int code,nuint msg,nint data);
    [DllImport("user32.dll",SetLastError=true)] internal static extern uint SendInput(uint count,ref Input input,int bytes);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point pt);
    [DllImport("user32.dll")] internal static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] internal static extern bool GetClipCursor(out Bounds rect);
    [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern nint GetShellWindow();
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd,out Bounds bounds);
    [DllImport("user32.dll")] internal static extern nint MonitorFromWindow(nint hwnd,int flags);
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(Point point,int flags);
    [DllImport("user32.dll")] internal static extern bool GetMonitorInfoW(nint display,ref Monitor mon);
    [DllImport("user32.dll")] internal static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool PeekMessageW(out Msg msg,nint hwnd,uint min,uint max,uint remove);
    [DllImport("user32.dll")] internal static extern nint DispatchMessageW(ref Msg msg);
    [DllImport("user32.dll",SetLastError=true)] internal static extern bool PostThreadMessageW(uint id,uint msg,nuint wp,nint lp);
    [DllImport("user32.dll",SetLastError=true)] internal static extern uint MsgWaitForMultipleObjectsEx(uint n,ref nint handle,uint ms,uint mask,uint flags);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(nint hwnd,int id,uint mods,uint vk);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint hwnd,int id);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll")] internal static extern nint GetModuleHandleW(nint module);
    [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll",SetLastError=true)] internal static extern nint CreateWaitableTimerExW(nint sa,nint name,uint flags,uint rights);
    [DllImport("kernel32.dll",SetLastError=true)] internal static extern bool SetWaitableTimer(nint timer,ref long due,int period,nint proc,nint arg,bool resume);
    [DllImport("kernel32.dll")] internal static extern bool CancelWaitableTimer(nint h);
    [DllImport("kernel32.dll")] internal static extern bool CloseHandle(nint h);
    internal static Rectangle VirtualScreen => new(GetSystemMetrics(76),GetSystemMetrics(77),GetSystemMetrics(78),GetSystemMetrics(79));
    internal static int Pixel(int x,int start,int length) =>
        (int)Math.Clamp((((long)x-start)*65536+32768)/length,0,65535);
}
