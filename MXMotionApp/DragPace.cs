using System.Runtime.InteropServices;
namespace MXMotion;

// The clock is only used during a native window drag at the top setting.
// There is exactly one measured endpoint, no prediction and no movement
// queue. Stretch it by a few ticks when the input has skipped a report.
internal sealed class DragPace
{
    int normal;
    double holdUntil;
    public void Reset(){normal=0;holdUntil=0;}
    public int Plan(double now,double gap,double estimate)
    {
        if(gap>=28 || gap<0 || estimate<5 || estimate>20)
        {
            Reset();
            return 0;
        }
        if(gap is >=5.8 and <=9.8)normal=Math.Min(normal+1,6);
        else if(gap<4.8)normal=Math.Max(0,normal-2);
        if(normal<2)return 0;
        if(gap>=11.5)holdUntil=now+600;
        // Ease back to eight updates on a clean signal.
        if(holdUntil==0 || now-holdUntil>=665)return 8;
        return 15-(int)(Math.Max(0,now-holdUntil)/95);
    }
    [StructLayout(LayoutKind.Sequential)] struct Gui
    {
        public int Size;
        public uint Flags;
        public nint Active,Focus,Capture,MenuOwner,Moving,Caret;
        public Win.Bounds CaretRect;
    }
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref Gui info);
    public static bool RealWindow(nint handle)
    {
        var g=new Gui{Size=Marshal.SizeOf<Gui>()};
        return handle!=0 && GetGUIThreadInfo(0,ref g) && (g.Flags&2)!=0 && g.Moving==handle;
    }
}
