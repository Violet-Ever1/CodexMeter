// Built only by build.ps1 -TestLayer. Uses temporary preferences, never live logs.
using System;
using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Threading;
using System.Reflection;

class LayerProbe {
    [STAThread] public static int Main(string[] args){
        try{
            var host=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            if(args.Length==3 && args[0]=="--cover"){
                var cover=new Window{
                    Title="Codex Meter test",ShowInTaskbar=false,ShowActivated=false,Topmost=true,
                    Width=110,Height=54,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                    Background=System.Windows.Media.Brushes.SlateGray,Opacity=.25,
                    Left=double.Parse(args[1],CultureInfo.InvariantCulture),
                    Top=double.Parse(args[2],CultureInfo.InvariantCulture)
                };
                cover.Loaded+=(o,e)=>cover.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
                    Console.WriteLine(new WindowInteropHelper(cover).Handle.ToInt64());
                    Console.Out.Flush();
                    var t=new Thread(()=>{Console.ReadLine();cover.Dispatcher.BeginInvoke(new Action(host.Shutdown));});
                    t.IsBackground=true;t.Start();
                }));
                var deadline=new DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
                deadline.Tick+=(o,e)=>host.Shutdown();
                deadline.Start();
                host.Run(cover);
                return 0;
            }
            App.CheckLayers();
            host.Shutdown();
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}

partial class App {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr hwnd,uint mode);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    static IntPtr H(Window w){return new WindowInteropHelper(w).Handle;}
    static bool Above(IntPtr upper,IntPtr lower){
        for(int i=0;i<512&&lower!=IntPtr.Zero;i++){
            lower=GetWindow(lower,3);
            if(lower==upper)return true;
        }
        return false;
    }
    static void Require(bool test,string name){
        if(!test)throw new Exception("FAIL "+name);
        Console.WriteLine("PASS "+name);
    }
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        t.Tick+=(o,e)=>{t.Stop();frame.Continue=false;};
        t.Start();Dispatcher.PushFrame(frame);
    }
    void Cover(Window w,string name){
        var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
            "--cover "+(w.Left+12).ToString(inv)+" "+(w.Top+12).ToString(inv)){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
        };
        using(var child=Process.Start(info)){
            try{
                var ready=child.StandardOutput.ReadLineAsync();
                if(!ready.Wait(5000))throw new Exception("cover timed out");
                IntPtr h=new IntPtr(long.Parse(ready.Result));
                Require(Above(h,H(w)),name+" obscured by a separate topmost process");
                // Start a complete polling interval, so a tick that became due
                // during process startup cannot make recovery look instant.
                Require(layerWatch.IsEnabled,name+" monitor active");
                layerWatch.Stop();layerWatch.Start();
                IntPtr focus=GetForegroundWindow();
                var clock=Stopwatch.StartNew();
                while(!Above(H(w),h)&&clock.ElapsedMilliseconds<1200)Pump(10);
                Require(Above(H(w),h),name+" returned above cover in "+clock.ElapsedMilliseconds+" ms");
                Require(focus==GetForegroundWindow(),name+" foreground unchanged");
                Pump(340);
                Require(Above(H(w),h),name+" stays above cover");
                Require(!TopLayer.Ensure(w,false),name+" stable order needs no further raise");
            }finally{
                child.StandardInput.Close();
                if(!child.WaitForExit(3000))child.Kill();
            }
        }
    }
    public static void CheckLayers(){
        string dir=Path.Combine(Path.GetTempPath(),"CodexMeterTest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string legacy=Path.Combine(dir,"window44.ini"),path=Path.Combine(dir,"window441.ini");
        File.WriteAllLines(legacy,new[]{"40","35","0","0","0","1","1"});
        var a=new App{settings=path};
        try{
            a.PrepareWindow();
            a.SetupMenu();a.StartLayerWatch();a.win.Show();
            a.win.Left=SystemParameters.WorkArea.Left+30;a.win.Top=SystemParameters.WorkArea.Top+30;
            a.split[2]=true;a.ApplyPanels();Pump(80);
            var main=a.win;var split=a.floating[2];
            Require(a.pinned&&File.ReadAllLines(path)[3]=="1"&&File.ReadAllLines(legacy)[3]=="0",
                "upgrade turns pin on without touching old settings");
            Require(TopLayer.IsPinned(H(main))&&TopLayer.IsPinned(H(split)),"main and detached pinned");
            a.Cover(main,"main");
            a.Cover(split,"detached");
            SetWindowPos(H(main),new IntPtr(-2),0,0,0,0,0x213);
            Require(!TopLayer.IsPinned(H(main)),"native topmost flag removed for test");
            Pump(480);
            Require(TopLayer.IsPinned(H(main)),"native topmost flag recovered");
            a.Pin();Pump(450);
            Require(!a.pinned&&!a.layerWatch.IsEnabled&&!TopLayer.IsPinned(H(main))&&!TopLayer.IsPinned(H(split)),
                "unpin stops repair for all windows");
            var b=new App{settings=path};
            b.PrepareWindow();
            Require(!b.pinned&&b.Find<TextBlock>("PinLabel").Text=="未置顶","manual unpin survives restart");
            b.win.Close();
            a.HideToTray();a.ShowPinned();Pump(80);
            Require(a.layerWatch.IsEnabled&&main.IsVisible&&split.IsVisible&&TopLayer.IsPinned(H(main))&&TopLayer.IsPinned(H(split)),
                "tray restores main and detached with pin enabled");
            a.HideToTray();Pump(360);
            Require(!main.IsVisible&&!split.IsVisible&&!a.layerWatch.IsEnabled,"tray hide stays hidden");
            a.Show();Pump(80);
            Require(a.layerWatch.IsEnabled&&TopLayer.IsPinned(H(main))&&TopLayer.IsPinned(H(split)),"show restarts layer watch");
        }finally{
            if(a.win!=null)a.win.Close();
            File.Delete(legacy);File.Delete(path);Directory.Delete(dir);
        }
    }
}
