using System;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using W=System.Windows;
using Forms=System.Windows.Forms;
using Shape=System.Windows.Shapes;
using Brush=System.Windows.Media.Brush;

[assembly: AssemblyTitle("Codex Meter")]
[assembly: AssemblyProduct("Codex Meter")]
[assembly: AssemblyVersion("4.4.1.0")]
[assembly: AssemblyFileVersion("4.4.1.0")]

class Snapshot { public Totals turn,session; public Frame frame;
    public string[] stats;
    public string id="",state="连接中";
    public double current,rate,seconds;
    public int count;
    public long completed;
    public bool fallback;
}
class Source {
    Route route=new Route(); Tail tail=new Tail(); Meter meter=new Meter(); Capture capture=new Capture(new Reader());
    string prior=null,file;
    int errors; double lastRate; long lastTime;

    public volatile bool logOnly,forecast=true;
    LocalIO io=new LocalIO();long stamp,lastSample;
    public Snapshot Read(){
        Snapshot s=new Snapshot();io.Sample();bool canSee=false;
        string id;
        try{id=route.Current();errors=0;}catch{
            if(++errors<3)throw;
            id=route.Recent();
        }
        if(prior!=id){
            prior=id;lastSample=0;stamp=0;lastTime=0;lastRate=0;file=null;tail=new Tail();meter.Reset();long ignore;capture.Poll(null,out ignore);
        }
        s.id=id;s.fallback=route.Fallback;
        if(id==""){s.state="未选本地会话";return s;}
        if(string.IsNullOrEmpty(file)||!File.Exists(file))file=route.PathFor(id);
        if(string.IsNullOrEmpty(file)||!File.Exists(file)){s.state="等待日志";return s;}
        tail.Poll(file);s.turn=tail.stats.turn;s.session=tail.stats.session; s.stats=tail.stats.Format();
        s.rate=tail.Rate;s.count=tail.Count;s.seconds=tail.Span/1000.0;s.completed=tail.Completed;
        s.state=route.Fallback?"最近活跃":logOnly?"仅日志":tail.Busy?"等待输出":"空闲";
        if(tail.Busy&&!logOnly&&!route.Fallback){
            long now;
            string str=capture.Poll(id,out now);
            if(str==null){s.state="仅日志";meter.Reset();}
            else {
                canSee=true;
                double value=meter.Tick(str,now);
                s.current=(value>0&&lastRate>0&&now-lastTime<1800)?(value+lastRate)*0.5:value;
                lastRate=value;lastTime=now;
                if(s.current>0)s.state="可见输出";
            }
        }else{long ignore;capture.Poll(null,out ignore);meter.Reset();}
        s.frame=new Frame(tail.stats,io,forecast&&tail.Busy&&s.current==0,canSee,s.current,lastSample!=0&&stamp!=tail.stats.stamp,Live.Now-lastSample);lastSample=s.frame.time;
        if(!canSee){lastRate=0;lastTime=0;}
        stamp=tail.stats.stamp;
        return s;
    }
}

partial class App {
    Window win;
    Forms.NotifyIcon tray;
    Source source=new Source();
    TextBlock id,speed,mode,status;Graphs graphs;
    Button fold,pin;
    Shape.Path chevron;
    Shape.Ellipse dot;
    StackPanel details;
    readonly Brush mint=new SolidColorBrush(Color.FromRgb(101,232,195)), gray=new SolidColorBrush(Color.FromRgb(158,173,189));
    string currentId;

    bool compact,sessionMode,expanded;
    Totals turn,session;
    static string Share(long part,long total){
        if(total<=0)return "—";
        double pct=100.0*part/total;
        if(part>0&&pct<0.01)return "<0.01%";
        if(part<total&&pct>99.99)return ">99.99%";
        return pct.ToString("0.##",inv)+"%";
    }
    void UsageBar(string key,Totals t){
        bool input=key=="In";
        long total=t==null?0:(input?t.input:t.output);
        long first=t==null?0:(input?t.cached:t.reason);
        string a=input?"缓存":"推理",b=input?"非缓存":"其他输出";
        Find<TextBlock>(key+"Total").Text=(input?"输入  ":"输出  ")+(t==null?"—":total.ToString("N0",inv));
        Find<TextBlock>(key+"Percent").Text=(input?"缓存命中率  ":"推理占比  ")+Share(first,total);
        Find<TextBlock>(key+"A").Text=a+"  "+(t==null?"—":first.ToString("N0",inv));
        Find<TextBlock>(key+"B").Text=b+"  "+(t==null?"—":(total-first).ToString("N0",inv));
        var band=Find<Border>(key+"Bar");
        string note=total==0?(t==null?"等待用量记录":"本项用量为 0"):a+"  "+Share(first,total)+"     "+b+"  "+Share(total-first,total);
        if(total==0)band.Background=ColorOf("#3B4650");
        else{
            var left=(Color)ColorConverter.ConvertFromString(input?"#65DFBC":"#BF9BFF");
            var right=(Color)ColorConverter.ConvertFromString(input?"#FFB260":"#68B9FF");
            double ratio=(double)first/total;
            double edge=first==0?0:first==total?1:Math.Max(.005,Math.Min(.995,ratio));
            if(edge!=ratio)note+="\n极小的非零部分以细线标示，以数字为准。";
            if(first==0||first==total)band.Background=new SolidColorBrush(first==0?right:left);
            else{
                var fill=new LinearGradientBrush();
                fill.StartPoint=new Point(0,0);fill.EndPoint=new Point(1,0);
                fill.GradientStops.Add(new GradientStop(left,0));
                fill.GradientStops.Add(new GradientStop(left,edge));
                fill.GradientStops.Add(new GradientStop(right,edge));
                fill.GradientStops.Add(new GradientStop(right,1));
                fill.Freeze();band.Background=fill;
            }
        }
        Find<StackPanel>(key+"Group").ToolTip=note;
        System.Windows.Automation.AutomationProperties.SetName(band,note);
    }
    void UpdateUsage(){
        var a=Find<Button>("ThisTurn");var b=Find<Button>("ThisSession");
        a.Foreground=sessionMode?gray:mint;b.Foreground=sessionMode?mint:gray;
        a.Background=sessionMode?Brushes.Transparent:ColorOf("#304941");
        b.Background=sessionMode?ColorOf("#304941"):Brushes.Transparent;
        Totals t=sessionMode?session:turn;
        string text=t==null?"等待 Codex 用量记录":t.Detail();
        Find<TextBlock>("AllTokens").Text=t==null?"—":t.Total.ToString("N0",inv);
        var d=Find<StackPanel>("Breakdown");
        UsageBar("In",t);UsageBar("Out",t);
        Find<TextBlock>("NetTotal").Text=t==null?"—":t.WithoutCache.ToString("N0",inv);
        d.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
        Find<TextBlock>("DropIcon").Text=expanded?"⌃":"⌄";
        Find<Button>("ExpandUsage").ToolTip=text+"\n\n累计 = 输入（含缓存）+ 输出（含推理）。\n按调用结算，不包含预测，也不重复添加工具消耗。";
    }
    void ChangeUsage(bool useSession,bool show){
        sessionMode=useSession;expanded=show;UpdateUsage();win.UpdateLayout();
        var area=SystemParameters.WorkArea;
        if(win.Top>=area.Top&&win.Top<area.Bottom&&win.Top+win.ActualHeight>area.Bottom)win.Top=Math.Max(area.Top,area.Bottom-win.ActualHeight);
        Save();
    }
    volatile bool stopped;

    string settings=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexMeter","window441.ini");
    static readonly CultureInfo inv=CultureInfo.InvariantCulture;
    static string diagnostic;
    static bool preview;
    static Mutex unique;
    static EventWaitHandle restore;
    [STAThread] public static void Main(string[] args){
        preview=args.Length>0&&args[0]=="--preview";
        if(args.Length==2&&args[0]=="--diagnostic")diagnostic=args[1];
        bool first;
        unique=new Mutex(true,@"Local\CodexMeter.Desktop.441"+(preview?".preview":""),out first);
        restore=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexMeter.Desktop.Show441"+(preview?".preview":""));
        if(!first){restore.Set();return;}
        try{
            var app=new Application();
            var view=new App();view.Open();app.Run(view.win);
        }catch(Exception e){
            if(preview||diagnostic!=null){Environment.ExitCode=1;File.WriteAllText("meter-error.txt",e.ToString());}
            else MessageBox.Show(e.Message,"Codex Meter");
        }finally{unique.ReleaseMutex();unique.Dispose();restore.Dispose();}
    }
    T Find<T>(string name) where T:class{return (T)win.FindName(name);}
    void PrepareWindow(){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("view"))win=(Window)XamlReader.Load(stream);
        id=Find<TextBlock>("Id");speed=Find<TextBlock>("Speed");mode=Find<TextBlock>("Mode");status=Find<TextBlock>("Status");
        graphs=new Graphs(Find<StackPanel>("Plots"));
        double factor=Math.Min(1.0,(SystemParameters.WorkArea.Height-12)/920.0);
        if(factor<1){((FrameworkElement)win.Content).LayoutTransform=new ScaleTransform(factor,factor);win.Width=388*factor;}
        pin=Find<Button>("Pin");fold=Find<Button>("Fold");chevron=Find<Shape.Path>("Chevron");
        details=Find<StackPanel>("Details");dot=Find<Shape.Ellipse>("Dot");        InitPanels();CreateOverlay();var area=SystemParameters.WorkArea;
        win.Left=area.Right-win.Width-24;win.Top=area.Top+Math.Max(0,Math.Min(65,area.Height-720));
        try{
            string dir=System.IO.Path.GetDirectoryName(settings);
            string config=new[]{settings,System.IO.Path.Combine(dir,"window44.ini"),System.IO.Path.Combine(dir,"window43.ini")}.FirstOrDefault(File.Exists);
            if(!preview&&File.Exists(config)){
                var p=File.ReadAllLines(config);
                double left=double.Parse(p[0],inv),top=double.Parse(p[1],inv);
                if(config!=settings&&left+388<=area.Right+1&&left+win.Width>area.Right)left=area.Right-win.Width-Math.Max(0,area.Right-left-388);
                if(left>=SystemParameters.VirtualScreenLeft&&left+win.Width<=SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth&&
                   top>=SystemParameters.VirtualScreenTop&&top+110<SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight){win.Left=left;win.Top=top;}
                ReadLayout(p);source.forecast=p.Length<7||p[6]=="1";compact=p[2]=="1";
                pinned=config!=settings||p[3]!="0";source.logOnly=p[4]=="1";
                win.Opacity=Math.Max(.65,Math.Min(1,double.Parse(p[5],inv)));
            }
        }catch{}
        win.Topmost=pinned;
        Find<Button>("ThisTurn").Click+=(o,e)=>ChangeUsage(false,expanded);
        Find<Button>("ThisSession").Click+=(o,e)=>ChangeUsage(true,expanded);
        Find<Button>("ExpandUsage").Click+=(o,e)=>ChangeUsage(sessionMode,!expanded);
        UpdateUsage();Refresh();
        win.MouseLeftButtonDown+=(o,e)=>{
            if(e.ClickCount==2){Toggle();return;}
            if(e.ButtonState==MouseButtonState.Pressed)try{win.DragMove();Save();}catch(InvalidOperationException){}
        };
        pin.Click+=(o,e)=>Pin();
        fold.Click+=(o,e)=>Toggle();
        Find<Button>("Close").Click+=(o,e)=>win.Close();
        win.Closed+=(o,e)=>{stopped=true;if(tray!=null){tray.Visible=false;tray.Dispose();}};
    }
    void Open(){
        PrepareWindow();
        if(preview){
            win.ShowActivated=false;
            win.Loaded+=(o,e)=>{
                try{
                    for(int i=0;i<31;i++){
                        var f=new Frame{time=Live.Now-(30-i)*1000,stage="首段等待 2.1 s",cu="本轮  5 次  ·  2 图  ·  文本约 1,058 tok",detail="CU  3.8 s   ·   CPU 1%     命令 CPU 12%"};
                        f.rates=new[]{35+Math.Cos(i*0.7)*12, i>26?850-i*20:-1.0,i>26?i*6-152:-1.0,-1.0,Math.Max(0,Math.Sin(i)*26),Math.Abs(Math.Cos(i*0.76))*62,i%8==0?536.0:0};
                        f.spans=new System.Collections.Generic.List<Segment>();
                        for(int j=0;j<3;j++)for(int k=0;k<3;k++){
                            long start=Live.Now-30000+k*8000+(j==1?2300:0);
                            f.spans.Add(new Segment{row=j,start=start,end=start+(j==0?2100:j==1?3300:7100),value=(j==0?360:j==1?30:45)*(k+2)/3.0});
                        }
                        Draw(new Snapshot{id="00000000-0000-0000-0000-000000000001",frame=f,stats=Example(),current=f.rates[0],state="可见输出",count=1405,rate=45.9,seconds=30.627,completed=1704103200000});
                    }
                    turn=new Totals(48000,36000,960,320);
                    session=new Totals(1280000,1024000,64000,24000);
                    UpdateUsage();Capture("sample.png");
                    ChangeUsage(true,true);Capture("totals.png");
                    if(Find<TextBlock>("AllTokens").Text!="1,344,000")throw new Exception("session total");
                    var bar=(LinearGradientBrush)Find<Border>("InBar").Background;
                    if(Math.Abs(bar.GradientStops[1].Offset-1024000.0/1280000)>0.000001)throw new Exception("cache proportion");
                    ChangeUsage(false,true);Capture("turn.png");
                    if(Find<TextBlock>("OutB").Text!="其他输出  640")throw new Exception("output split");
                    session=new Totals(100,0,100,100);ChangeUsage(true,true);
                    if(!(Find<Border>("InBar").Background is SolidColorBrush)||Share(100,100)!="100%")throw new Exception("endpoint");
                    session=new Totals(0,0,0,0);UpdateUsage();
                    if(Find<TextBlock>("InPercent").Text.Contains("%"))throw new Exception("zero denominator");
                    session=new Totals(10000000,9999999,1000000,1);UpdateUsage();
                    if(Share(9999999,10000000)!=">99.99%"||Share(1,1000000)!="<0.01%")throw new Exception("tiny segments");
                    ChangeUsage(false,false);
                    if(Find<TextBlock>("AllTokens").Text!="48,960")throw new Exception("turn total");
                    if(!overlay.HasLeft||!overlay.HasRight||overlay.active.Length!=7||win.ActualHeight>390)throw new Exception("dual axis");
                    double small=win.ActualHeight;
                    SetView(false);Capture("rows.png");
                    if(win.ActualHeight<=small||plots.Visibility!=Visibility.Visible)throw new Exception("row toggle");
                    SetView(true);
                    shown[1]=shown[5]=false;ApplyPanels(false);Capture("selected.png");
                    overlay.Check();Capture("scrub.png");overlay.Restore();
                    overlay.FocusOne(2);Capture("focus.png");overlay.FocusOne(-1);
                    if(overlay.active.Length!=5||overlay.active.Contains(6)||overlay.active.Contains(4))throw new Exception("selection order");
                    shown[6]=false;ApplyPanels(false);Capture("left.png");
                    if(overlay.HasRight||!overlay.HasLeft)throw new Exception("left only");
                    for(int i=0;i<7;i++)shown[i]=i>=5;ApplyPanels(false);Capture("right.png");
                    if(!overlay.HasRight||overlay.HasLeft)throw new Exception("right only");
                    for(int i=0;i<7;i++)shown[i]=true;ApplyPanels(false);
                    var old=new Snapshot{id=currentId,state="空闲",count=1405,rate=45.9,seconds=30.627,completed=1704103200000,stats=Example(),frame=new Frame{time=Live.Now+1000}};
                    Draw(old);
                    if(graphs.charts[1].values.Last().rate!=0||graphs.charts[2].values.Last().rate!=0||!overlay.AllZero()||speed.Text!="0"||graphs.nums.Any(x=>!x.Text.StartsWith("0 ")))throw new Exception("stale idle value");
                    Capture("idle.png");
                    Draw(new Snapshot{id=currentId,state="采样中",current=12,frame=new Frame{rates=new[]{12.0,300,42,-1,16,24,120}}});
                    graphs.CancelForecast();overlay.Redraw();
                    if(graphs.nums[1].Text!="0 tok/s"||graphs.nums[2].Text!="0 tok/s")throw new Exception("prediction disable");
                    Expire(2500);
                    if(!overlay.AllZero()||speed.Text!="0"||status.Text!="采样延迟")throw new Exception("watchdog");
                    Draw(new Snapshot{id="other",state="空闲",stats=Example()});
                    if(!overlay.AllZero()||graphs.charts.Any(c=>c.values.Any(v=>v.rate>0)))throw new Exception("switch clear");
                    SetView(false);
                    if(graphs.nums.Any(x=>!x.Text.StartsWith("0 ")))throw new Exception("row clear");
                    SetView(true);
                    Toggle();Capture("compact.png");Toggle();
                    SetupMenu();
                    px[2]=180;py[2]=145;
                    shown[0]=false;shown[1]=false;split[2]=true;split[5]=true;ApplyPanels();
                    if(overlay.active.Length!=3||overlay.active.Contains(1)||overlay.active.Contains(4))throw new Exception("removed from overlay");
                    if(plots.Children.Count!=5||floating.Count(w=>w!=null)!=2)throw new Exception("detach");
                    var layoutState=Enumerable.Repeat("",7).Concat(Layout()).ToArray();
                    shown[0]=true;px[2]=20;py[2]=20;split[2]=false;
                    ReadLayout(layoutState);
                    if(shown[0]||px[2]!=180||py[2]!=145||!split[2])throw new Exception("remember positions");
                    Draw(new Snapshot{id=currentId,stats=Example(),frame=new Frame{stage="等待片段",detail="布局验证",cu="本轮  5 次"},state="采样中"});
                    Capture("mixed.png");
                    floating[2].Close();if(split[2]||plots.Children.Count!=6)throw new Exception("restore");
                    for(int j=0;j<7;j++){shown[j]=true;split[j]=true;}ApplyPanels();
                    if(floating.Count(w=>w!=null)!=7||plots.Children.Count!=0)throw new Exception("split");
                    for(int j=0;j<7;j++)split[j]=false;ApplyPanels();
                    if(plots.Children.Count!=7||floating.Any(w=>w!=null)||!Enumerable.Range(0,7).All(j=>plots.Children[j]==blocks[j]))throw new Exception("order");
                    File.WriteAllText("layout-ok.txt","PASS stacked input and output, 0%, 100%, tiny fractions, zero denominator, turn/session totals, stale idle zero, prediction disabled, watchdog, session switch, row clear, overlay, rows, dual axis, left only, right only, mapping, detach, hide, restore, split all, merge, order, remember positions, detached draw");
                }finally{win.Close();}
            };
            return;
        }
        SetupMenu();StartLayerWatch();
        win.Loaded+=(o,e)=>{ApplyPanels(!File.Exists(settings));KeepOnTop(true);};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        timer.Tick+=(o,e)=>{if(restore.WaitOne(0))Show();Expire(refreshClock.ElapsedMilliseconds);};
        timer.Start();
        var thread=new Thread(Poll){IsBackground=true};thread.SetApartmentState(ApartmentState.MTA);thread.Start();
    }
    static string[] Example(){
        return new Stats{stamp=1704103215000,input=24000,cached=18000,reason=120,output=480,wait=2118,thinking=2739,total=10663,cmdMS=634,cmdEnd=1704103204000,exit="0"}.Format();
    }
    void Capture(string path){
        win.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)win.ActualWidth*2,(int)win.ActualHeight*2,192,192,PixelFormats.Pbgra32);
        bitmap.Render(win);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var file=File.Create(path))encoder.Save(file);
    }
    void SetupMenu(){
        var menu=new ContextMenu();PanelMenu(menu);
        var top=Add(menu,"始终置顶",Pin);var tiny=Add(menu,"精简模式",Toggle);
        var pred=Add(menu,"显示首段历史预测",()=>{source.forecast=!source.forecast;if(!source.forecast){graphs.CancelForecast();overlay.Redraw();}Save();});
        var logs=Add(menu,"停用界面文字采样",()=>{source.logOnly=!source.logOnly;Save();});
        logs.ToolTip="关闭每秒可见文本估算，不再调用辅助功能读取文字";
        var opacity=new MenuItem{Header="不透明度"};menu.Items.Add(opacity);
        foreach(int val in new[]{100,90,80,70}){
            int v=val;var item=new MenuItem{Header=v+"%"};
            item.Click+=(o,e)=>{win.Opacity=v/100.0;Save();};opacity.Items.Add(item);
        }
        menu.Opened+=(o,e)=>{top.IsChecked=pinned;tiny.IsChecked=compact;logs.IsChecked=source.logOnly;pred.IsChecked=source.forecast;
            foreach(MenuItem item in opacity.Items)item.IsChecked=(string)item.Header==Math.Round(win.Opacity*100)+"%";};
        menu.Items.Add(new Separator());
        Add(menu,"收起到托盘",HideToTray);
        Add(menu,"关于速率和隐私",About);
        Add(menu,"退出",()=>win.Close());win.ContextMenu=menu;
        tray=new Forms.NotifyIcon {Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),Text="Codex Meter",Visible=true};
        tray.MouseClick+=(o,e)=>{if(e.Button==Forms.MouseButtons.Left)win.Dispatcher.BeginInvoke(new Action(Show));};
        var pop=new Forms.ContextMenuStrip();
        pop.Items.Add("显示并置顶",null,(o,e)=>ShowPinned());
        pop.Items.Add("显示悬浮窗",null,(o,e)=>Show());pop.Items.Add("退出",null,(o,e)=>win.Close());tray.ContextMenuStrip=pop;
    }
    MenuItem Add(ContextMenu menu,string label,Action fn){
        var item=new MenuItem{Header=label};item.Click+=(o,e)=>fn();menu.Items.Add(item);return item;
    }
    void About(){
        string license;
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("license")))license=reader.ReadToEnd();
        MessageBox.Show(win,"Codex Meter   ·   4.4.1\n\n叠加图按单位分轴，鼠标移动查看历史，单击图例聚焦。\n\n实时估算：每秒通过 Windows 辅助功能读取当前 Codex 对话可见的回复增量，使用 o200k_base 估算。界面批量刷新、折叠和 Markdown 会影响读数。\n\n没有当前增量或有效预测时显示 0。采样中断超过约 2 秒时清零并提示。历史均速只在曲线和悬停详情中查看。总输出仅在新用量到达时显示一次结算均速。\n\n虚线为历史预测，可在右键菜单关闭。输入、推理及总输出实线根据调用日志回填区间平均值。下方两条曲线按秒统计全机 Codex 相关进程 I/O。悬停查看细节。\n\n会话标识取自桌面端最近路由，若不可用则标记最近活跃。程序不联网，不保存正文。右键可选择停用界面文字采样。\n\n"+license,"关于 Codex Meter");
    }
    void Show(){
        if(win.WindowState==WindowState.Minimized)win.WindowState=WindowState.Normal;
        win.Show();
        foreach(var w in floating)if(w!=null){
            if(w.WindowState==WindowState.Minimized)w.WindowState=WindowState.Normal;
            w.Show();
        }
        var desktop=new Rect(SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenTop,
          SystemParameters.VirtualScreenWidth,SystemParameters.VirtualScreenHeight);
        if(!desktop.IntersectsWith(new Rect(win.Left,win.Top,win.Width,80))){
            win.Left=SystemParameters.WorkArea.Right-win.Width-24;win.Top=SystemParameters.WorkArea.Top+85;
        }
        if(pinned)KeepOnTop(true);else win.Activate();
    }
    void Toggle(){compact=!compact;Refresh();if(!preview){win.UpdateLayout();if(win.Top<SystemParameters.WorkArea.Bottom&&win.Top+win.ActualHeight>SystemParameters.WorkArea.Bottom)win.Top=SystemParameters.WorkArea.Bottom-win.ActualHeight;Save();}}
    void Pin(){SetPinned(!pinned);}
    void Refresh(){
        details.Visibility=(compact||!Enumerable.Range(0,7).Any(i=>shown[i]&&!split[i]))?Visibility.Collapsed:Visibility.Visible;
        RefreshOverlay();
        SyncPopouts();
        chevron.Data=Geometry.Parse(compact?"M1,3 L6,8 L11,3":"M1,8 L6,3 L11,8");
        Find<Shape.Path>("PinIcon").Stroke=pin.Foreground=pinned?mint:ColorOf("#D2DCE6");
        pin.Background=pinned?ColorOf("#23413B"):ColorOf("#303740");
        Find<TextBlock>("PinLabel").Text=pinned?"置顶":"未置顶";
        pin.ToolTip=pinned?"已置顶 · 被遮挡时自动恢复，不切换输入焦点。点击可取消。":"点击让主窗和独立窗口始终置顶";
        System.Windows.Automation.AutomationProperties.SetName(pin,pinned?"取消置顶":"始终置顶");
    }
    void Save(){
        if(preview)return;SyncPopouts();try{Directory.CreateDirectory(System.IO.Path.GetDirectoryName(settings));File.WriteAllLines(settings,new[]{win.Left.ToString(inv),win.Top.ToString(inv),compact?"1":"0",pinned?"1":"0",source.logOnly?"1":"0",win.Opacity.ToString(inv),source.forecast?"1":"0"}.Concat(Layout()));}catch{}
    }
    readonly Stopwatch refreshClock=Stopwatch.StartNew();
    long lastDraw,lastBlank;
    void Expire(long now){
        if(currentId==null||now-lastDraw<2100||now-lastBlank<950)return;
        lastBlank=now;
        Draw(new Snapshot{id=currentId,state="采样延迟",frame=new Frame{detail="等待新样本"}});
    }
    void Poll(){
        while(!stopped){
            var watch=Stopwatch.StartNew();
            Snapshot s;
            try{s=source.Read();}catch(Exception ex){s=new Snapshot{state="日志暂不可用"};if(diagnostic!=null)s.state=ex.GetType().Name;}
            if(diagnostic!=null)try{File.AppendAllText(diagnostic,DateTime.Now.ToString("HH:mm:ss")+" "+s.id.Substring(Math.Max(0,s.id.Length-4))+" "+s.state+" "+s.current.ToString("F1")+" "+s.count+" "+s.rate.ToString("F1")+" "+watch.ElapsedMilliseconds+Environment.NewLine);}catch{}
            if(stopped)break;
            long when=refreshClock.ElapsedMilliseconds;
            bool delayed=watch.ElapsedMilliseconds>2100;
            try{win.Dispatcher.BeginInvoke(new Action(()=>{
                if(stopped||delayed||refreshClock.ElapsedMilliseconds-when>1400)return;
                lastDraw=refreshClock.ElapsedMilliseconds;
                Draw(s);
            }));}catch{return;}
            Thread.Sleep(Math.Max(50,1000-(int)watch.ElapsedMilliseconds));
        }
    }
    void Draw(Snapshot s){
        bool reset=currentId!=s.id;currentId=s.id;
        bool live=s.current>0;
        string suffix=s.id.Length>=6?s.id.Substring(s.id.Length-6):"";
        id.Text=suffix==""?"":"#"+suffix;
        id.ToolTip=s.id==""?"自动跟随 Codex 本地会话":s.id;
        speed.Text=live?s.current.ToString("F1"):"0";
        speed.FontSize=speed.Text.Length>6?30:speed.Text.Length>5?34:39;
        speed.Foreground=live?mint:Brushes.White;
        mode.Text=live?"实时估算":"可见回复";
        mode.Foreground=dot.Fill=live?mint:gray;
        status.Text=s.state;
        if(reset&&s.id!=""||s.turn!=null||s.session!=null){
            bool changed=reset||s.turn!=turn||s.session!=session;
            turn=s.turn;session=s.session;if(changed)UpdateUsage();
        }else if(s.id==""&&s.state=="未选本地会话"){turn=session=null;UpdateUsage();}
        if(!source.forecast&&s.frame!=null){s.frame.rates[1]=s.frame.rates[2]=-1;}
        graphs.Draw(s,reset);if(reset)overlay.ResetView();else if(overlayMode&&!compact)overlay.Redraw();if(reset)SyncPopouts();
        Find<TextBlock>("Foot").Text=s.frame==null?"等待采样":s.frame.detail;
        if(tray!=null)tray.Text="Codex Meter   "+speed.Text+" tok/s   "+mode.Text;
    }
}

