using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

partial class App {

    static readonly string[] titles={"可见回复","文本入队","新输入","推理","总输出","命令写入","Computer Use"};
    Border[] blocks=new Border[7];
    Window[] floating=new Window[7];
    bool[] shown=Enumerable.Repeat(true,7).ToArray();
    bool[] split=new bool[7];
    double[] px=Enumerable.Repeat(double.NaN,7).ToArray(),py=Enumerable.Repeat(double.NaN,7).ToArray();
    StackPanel plots;
    bool ending,working;
    MenuItem[] checks=new MenuItem[7],individual=new MenuItem[7];
    static Brush ColorOf(string value){return (Brush)new BrushConverter().ConvertFromString(value);}
    void InitPanels(){
        plots=Find<StackPanel>("Plots");
        for(int i=0;i<7;i++){
            int j=i;
            blocks[i]=(Border)plots.Children[i];
            var head=(Grid)((StackPanel)blocks[i].Child).Children[0];
            var num=(TextBlock)head.Children[1];
            num.Margin=new Thickness(0,0,23,0);
            var pop=new Button{Content="↗",Width=21,Height=21,FontSize=14,HorizontalAlignment=HorizontalAlignment.Right,ToolTip="拆到独立窗口"};
            pop.Click+=(o,e)=>{split[j]=!split[j];if(!split[j])compact=false;ApplyPanels();};
            head.Children.Add(pop);
        }
        var btn=Find<Button>("Options");
        btn.Click+=(o,e)=>{
            win.ContextMenu.PlacementTarget=btn;
            win.ContextMenu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
            win.ContextMenu.IsOpen=true;
        };
        win.ContextMenuOpening+=(o,e)=>{if(win.ContextMenu!=null)win.ContextMenu.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;};
        win.Closing+=(o,e)=>{ending=true;foreach(Window w in floating)if(w!=null)w.Close();};
    }
    void PanelMenu(ContextMenu m){
        var select=new MenuItem{Header="显示曲线"};
        var dock=new MenuItem{Header="独立窗口"};
        m.Items.Add(select);m.Items.Add(dock);
        for(int i=0;i<7;i++){
            int j=i;
            var check=new MenuItem{Header=titles[i],IsCheckable=true,StaysOpenOnClick=true};
            check.Click+=(o,e)=>{shown[j]=check.IsChecked;if(shown[j]&&!split[j])compact=false;ApplyPanels();};
            checks[i]=check;select.Items.Add(check);
            var box=new MenuItem{Header=titles[i],IsCheckable=true,StaysOpenOnClick=true};
            box.Click+=(o,e)=>{shown[j]=true;split[j]=box.IsChecked;if(!split[j])compact=false;ApplyPanels();};
            individual[i]=box;dock.Items.Add(box);
        }
        m.Opened+=(o,e)=>SyncChecks();
        select.Items.Add(new Separator());dock.Items.Add(new Separator());
        var show=new MenuItem{Header="全部显示"};show.Click+=(o,e)=>{compact=false;for(int i=0;i<7;i++)shown[i]=true;ApplyPanels();};select.Items.Add(show);
        var hide=new MenuItem{Header="全部隐藏"};hide.Click+=(o,e)=>{for(int i=0;i<7;i++)shown[i]=false;ApplyPanels();};select.Items.Add(hide);
        var all=new MenuItem{Header="拆分已选曲线"};all.Click+=(o,e)=>{for(int i=0;i<7;i++)split[i]=shown[i];ApplyPanels();};dock.Items.Add(all);
        Add(m,"全部合并到主窗",()=>{compact=false;Array.Clear(split,0,7);ApplyPanels();});
        Add(m,"恢复默认布局",()=>{overlayMode=true;compact=false;Array.Clear(split,0,7);for(int i=0;i<7;i++){shown[i]=true;px[i]=py[i]=double.NaN;}ApplyPanels();for(int i=0;i<7;i++)px[i]=py[i]=double.NaN;Save();});
        m.Items.Add(new Separator());
    }
    void SyncChecks(){
        for(int i=0;i<7;i++){
            if(checks[i]!=null)checks[i].IsChecked=shown[i];
            if(individual[i]!=null)individual[i].IsChecked=split[i]&&shown[i];
        }
    }
    void ReadLayout(string[] p){
        overlayMode=p.Length<15||p[14]=="overlay";
        sessionMode=p.Length>15&&p[15]=="session";
        expanded=p.Length>16&&p[16]=="expanded";
        for(int i=0;i<7&&p.Length>7+i;i++){
            var parts=p[7+i].Split('|');
            if(parts.Length!=4)continue;
            shown[i]=parts[0]=="1";split[i]=parts[1]=="1";
            px[i]=double.Parse(parts[2],inv);py[i]=double.Parse(parts[3],inv);
        }
    }
    IEnumerable<string> Layout(){
        for(int i=0;i<7;i++)yield return (shown[i]?"1":"0")+"|"+(split[i]?"1":"0")+"|"+px[i].ToString(inv)+"|"+py[i].ToString(inv);
        yield return overlayMode?"overlay":"rows";
        yield return sessionMode?"session":"turn";yield return expanded?"expanded":"collapsed";
    }
    void Remember(int j,Window w){px[j]=w.Left;py[j]=w.Top;}
    static void Drag(Window w,MouseButtonEventArgs e){
        if(e.ButtonState==MouseButtonState.Pressed)try{w.DragMove();}catch(InvalidOperationException){}
    }
    Window PopOut(int i){
        var padding=new Border{CornerRadius=new CornerRadius(13),BorderThickness=new Thickness(1),BorderBrush=ColorOf("#3A424B"),Background=ColorOf("#FC15191F"),Padding=new Thickness(13,6,13,6)};
        Window w=new Window{Title="Codex Meter · "+titles[i],Width=324,ShowInTaskbar=false,ShowActivated=false,
            SizeToContent=SizeToContent.Height,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            AllowsTransparency=true,Topmost=pinned,Opacity=win.Opacity,Background=Brushes.Transparent,
            Content=padding,FontFamily=win.FontFamily,Foreground=Brushes.White,UseLayoutRounding=true};
        w.Resources=win.Resources;
        var panel=new StackPanel();padding.Child=panel;
        var title=new Grid{Height=21};
        var caption=new TextBlock{Text="Codex   "+id.Text+"   ·   30 s",Foreground=ColorOf("#94A5B9"),FontSize=11,VerticalAlignment=VerticalAlignment.Center};
        title.Children.Add(caption);
        w.Tag=caption;
        var close=new Button{Content="×",Width=21,Height=21,FontSize=15,HorizontalAlignment=HorizontalAlignment.Right,ToolTip="放回主窗"};
        close.Click+=(o,e)=>w.Close();
        title.Children.Add(close);panel.Children.Add(title);panel.Children.Add(blocks[i]);
        var menu=new ContextMenu();
        Add(menu,"放回主窗",()=>w.Close());
        Add(menu,"隐藏这条曲线",()=>{shown[i]=false;ApplyPanels();});
        var top=Add(menu,"始终置顶（所有窗口）",Pin);
        menu.Opened+=(o,e)=>top.IsChecked=pinned;
        Add(menu,"显示主窗",Show);
        w.ContextMenu=menu;
        w.MouseLeftButtonDown+=(o,e)=>{if(e.ClickCount==2){w.Close();return;}Drag(w,e);Remember(i,w);Save();};
        var area=SystemParameters.WorkArea;
        double anchor=win.Left-336;
        if(anchor<area.Left)anchor=win.Left+win.Width+10;
        int perCol=Math.Max(1,(int)((area.Height-15)/122));
        bool saved=px[i]>=SystemParameters.VirtualScreenLeft&&px[i]+324<=SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth&&py[i]>=SystemParameters.VirtualScreenTop&&py[i]+112<=SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight;
        w.Left=saved?px[i]:Math.Max(area.Left,Math.Min(area.Right-324,anchor+(i/perCol)*(anchor>win.Left?334:-334)));
        w.Top=saved?py[i]:area.Top+10+(i%perCol)*122;
        w.Closed+=(o,e)=>{
            if(ending)return;
            panel.Children.Remove(blocks[i]);floating[i]=null;
            if(working)return;
            Remember(i,w);split[i]=false;compact=false;ApplyPanels();
        };
        return w;
    }
    void ApplyPanels(bool save=true){
        working=true;
        try{
            for(int i=0;i<7;i++){
                bool separate=shown[i]&&split[i];
                var head=(Grid)((StackPanel)blocks[i].Child).Children[0];
                var btn=(Button)head.Children[2];
                btn.Content=separate?"↙":"↗";btn.ToolTip=separate?"放回主窗":"拆到独立窗口";
                if(!separate&&floating[i]!=null){Remember(i,floating[i]);floating[i].Close();}
                if(separate&&floating[i]==null){
                    if(plots.Children.Contains(blocks[i]))plots.Children.Remove(blocks[i]);
                    blocks[i].Visibility=Visibility.Visible;
                    floating[i]=PopOut(i);floating[i].Show();if(pinned)TopLayer.Ensure(floating[i],true);
                }
                if(!separate){
                    if(!plots.Children.Contains(blocks[i])){
                        int pos=0;for(int k=0;k<i;k++)if(plots.Children.Contains(blocks[k]))pos++;
                        plots.Children.Insert(pos,blocks[i]);
                    }
                    blocks[i].Visibility=shown[i]?Visibility.Visible:Visibility.Collapsed;
                }
            }
            Refresh();SyncChecks();
            win.UpdateLayout();
            var area=SystemParameters.WorkArea;
            if(win.Top>=area.Top&&win.Top<area.Bottom&&win.Top+win.ActualHeight>area.Bottom)win.Top=Math.Max(area.Top,area.Bottom-win.ActualHeight);
            if(save)Save();
        }finally{working=false;}
    }
    void SyncPopouts(){
        foreach(var w in floating)if(w!=null){
            w.Topmost=pinned;w.Opacity=win.Opacity;
            ((TextBlock)w.Tag).Text="Codex   "+id.Text+"   ·   30 s";
        }
    }
}

