using System;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Diagnostics;

// Work in native screen pixels, also when monitors use different DPI settings.
static class TopLayer {
    const int GWL_EXSTYLE=-20, WS_EX_TOPMOST=8;
    const uint GW_HWNDPREV=3;
    const uint SWP_NOSIZE=1, SWP_NOMOVE=2, SWP_NOACTIVATE=16, SWP_NOOWNERZORDER=512;
    const int DWMWA_CLOAKED=14;
    static readonly IntPtr HWND_TOPMOST=new IntPtr(-1);
    static readonly uint own=ProcessId();
    static uint ProcessId(){using(var p=Process.GetCurrentProcess())return (uint)p.Id;}
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds {
        public int left,top,right,bottom;
        public bool Overlaps(Bounds b){
            return left<b.right&&right>b.left&&top<b.bottom&&bottom>b.top;
        }
    }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Bounds bounds);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint relation);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int size);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);

    static bool Cloaked(IntPtr h){
        int value;
        return DwmGetWindowAttribute(h,DWMWA_CLOAKED,out value,4)==0 && value!=0;
    }
    static bool IsPopup(IntPtr h){
        var name=new StringBuilder(96);
        GetClassName(h,name,name.Capacity);
        switch(name.ToString()){
            case "#32768": case "tooltips_class32": case "SysShadow":
            case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd":
            case "NotifyIconOverflowWindow": case "TaskListThumbnailWnd":
            case "MultitaskingViewFrame": case "XamlExplorerHostIslandWindow":
                return true;
        }
        return false;
    }
    internal static bool IsPinned(IntPtr h){return (GetWindowLong(h,GWL_EXSTYLE)&WS_EX_TOPMOST)!=0;}
    static bool Covered(IntPtr h){
        Bounds self;
        if(!GetWindowRect(h,out self))return false;
        // Only inspect windows above this one. Never move foreign windows or
        // compete with our own detached charts, context menus or tooltips.
        IntPtr other=h;
        for(int n=0;n<512;n++){
            IntPtr prev=GetWindow(other,GW_HWNDPREV);
            if(prev==IntPtr.Zero||prev==other||prev==h)break;
            other=prev;
            if(!IsWindowVisible(other)||IsIconic(other))continue;
            uint pid;
            if(GetWindowThreadProcessId(other,out pid)==0||pid==own)continue;
            Bounds r;
            if(!GetWindowRect(other,out r)||r.left>=r.right||r.top>=r.bottom||!self.Overlaps(r))continue;
            if(!Cloaked(other)&&!IsPopup(other))return true;
        }
        return false;
    }
    internal static bool Ensure(Window w,bool force){
        if(w==null||!w.IsVisible||w.WindowState==WindowState.Minimized)return false;
        IntPtr h=new WindowInteropHelper(w).Handle;
        if(h==IntPtr.Zero||!IsWindowVisible(h)||IsIconic(h)||Cloaked(h))return false;
        if(!force&&IsPinned(h)&&!Covered(h))return false;
        return SetWindowPos(h,HWND_TOPMOST,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE|SWP_NOOWNERZORDER);
    }
}

partial class App {
    // User intent is separate from the current Win32 style, which can be lost.
    bool pinned=true;
    void KeepOnTop(bool force=false){
        if(!pinned||stopped||ending||!win.IsVisible)return;
        if(!force && (win.ContextMenu!=null&&win.ContextMenu.IsOpen ||
            tray!=null&&tray.ContextMenuStrip!=null&&tray.ContextMenuStrip.Visible))return;
        if(!win.Topmost)win.Topmost=true;
        TopLayer.Ensure(win,force);
        foreach(var w in floating){
            if(w==null||!w.IsVisible)continue;
            if(!w.Topmost)w.Topmost=true;
            TopLayer.Ensure(w,force);
        }
    }
    void SetPinned(bool on){
        pinned=on;
        win.Topmost=on;
        if(layerWatch!=null)layerWatch.IsEnabled=on&&win.IsVisible&&!ending;
        Refresh();
        KeepOnTop(true);
        Save();
    }
    void ShowPinned(){
        SetPinned(true);
        Show();
    }
    void HideToTray(){
        foreach(var w in floating)if(w!=null)w.Hide();
        win.Hide();
    }
    void StartLayerWatch(){
        var watch=new System.Windows.Threading.DispatcherTimer{
            Interval=TimeSpan.FromMilliseconds(300)
        };
        watch.Tick+=(o,e)=>KeepOnTop();
        win.IsVisibleChanged+=(o,e)=>{
            if(win.IsVisible&&!ending&&pinned){KeepOnTop(true);watch.Start();}
            else watch.Stop();
        };
        win.Closed+=(o,e)=>watch.Stop();
        win.StateChanged+=(o,e)=>KeepOnTop();
        win.Deactivated+=(o,e)=>win.Dispatcher.BeginInvoke(new Action(()=>KeepOnTop()));
        if(win.IsVisible&&pinned)watch.Start();
        layerWatch=watch;
    }
    System.Windows.Threading.DispatcherTimer layerWatch;
}
