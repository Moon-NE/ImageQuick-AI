using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ImageQuick;
internal sealed partial class Viewer
{
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size;public NativeRect Monitor,Work;public int Flags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out NativeRect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);

    void InitializeFrame(){
        var source=(HwndSource)PresentationSource.FromVisual(this)!;
        source.AddHook(HeaderHitTest);
        // Work in screen pixels so a smaller or high-DPI secondary display keeps its caption in reach.
        Loaded+=(_,_)=>{
            var hwnd=source.Handle;
            var monitor=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
            if(WindowState!=WindowState.Normal||!GetMonitorInfo(MonitorFromWindow(hwnd,2),ref monitor)||!GetWindowRect(hwnd,out var rect))return;
            var area=monitor.Work;
            var dpi=VisualTreeHelper.GetDpi(this);
            MinWidth=Math.Min(MinWidth,(area.Right-area.Left)/dpi.DpiScaleX);
            MinHeight=Math.Min(MinHeight,(area.Bottom-area.Top)/dpi.DpiScaleY);
            int width=Math.Min(rect.Right-rect.Left,area.Right-area.Left),height=Math.Min(rect.Bottom-rect.Top,area.Bottom-area.Top);
            int x=Math.Clamp(rect.Left,area.Left,area.Right-width),y=Math.Clamp(rect.Top,area.Top,area.Bottom-height);
            if(x!=rect.Left||y!=rect.Top||x+width!=rect.Right||y+height!=rect.Bottom)
                SetWindowPos(hwnd,IntPtr.Zero,x,y,width,height,0x14); // SWP_NOACTIVATE | SWP_NOZORDER
        };
    }
    IntPtr HeaderHitTest(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled){
        const int wmNcHitTest=0x84,htCaption=2;
        if(msg!=wmNcHitTest||full||!header.IsVisible)return IntPtr.Zero;
        long coords=lParam.ToInt64();
        var point=header.PointFromScreen(new(unchecked((short)coords),unchecked((short)(coords>>16))));
        if(!new Rect(header.RenderSize).Contains(point))return IntPtr.Zero;
        var hit=VisualTreeHelper.HitTest(header,point)?.VisualHit;
        for(var node=hit;node!=null&&node!=header;node=VisualTreeHelper.GetParent(node)){
            if(node is Button)return IntPtr.Zero;
        }
        handled=true;
        return new IntPtr(htCaption);
    }
}
