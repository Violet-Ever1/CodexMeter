using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls;
using System.Globalization;
using System.Collections.Generic;

class Overlay : FrameworkElement {
    readonly Graphs data;
    readonly int[] order={0,6,1,2,3,4,5};
    readonly string[] labels={"可见回复","新输入","推理","总输出","命令写入","CU 读写","文本入队"};
    readonly StackPanel legend;
    readonly Brush dim=Paint("#99A9B9"),high=Paint("#EFF3FA"),blue=Paint("#98C9F8"),warm=Paint("#FFC988");
    readonly Pen grid=new Pen(Paint("#303945"),1);
    readonly Typeface face=new Typeface("Segoe UI");
    readonly Button[] buttons=new Button[7];
    readonly TextBlock[] numbers=new TextBlock[7];
    readonly Border[] tiles=new Border[7];
    readonly Action<int> detach;
    public int[] active=new int[0];
    public bool HasLeft{get{return active.Any(i=>!Right(i));}}
    public bool HasRight{get{return active.Any(Right);}}
    static bool Right(int i){return i==4||i==5;}
    static Brush Paint(string hex){return (Brush)new BrushConverter().ConvertFromString(hex);}
    int focus=-1,hover=-1;
    double pointer=-1;
    long end;
    public Overlay(Graphs graphs,StackPanel list,Action<int> pop){
        data=graphs;legend=list;detach=pop;Height=143;ClipToBounds=true;
        MouseMove+=(o,e)=>{pointer=e.GetPosition(this).X;Redraw();};
        MouseLeave+=(o,e)=>{pointer=-1;Redraw();};
        for(int i=0;i<7;i++)MakeTile(i);
    }
    void MakeTile(int i){
        var bg=new Border{CornerRadius=new CornerRadius(5),Padding=new Thickness(3,0,2,0),Margin=new Thickness(1,1,1,0),Height=22};
        tiles[i]=bg;
        var box=new Grid();bg.Child=box;
        var gear=new Button{Content="↗",FontSize=12,Width=18,Height=20,HorizontalAlignment=HorizontalAlignment.Right,ToolTip="拆到独立窗口"};
        gear.Click+=(o,e)=>detach(i);
        var button=new Button{Width=double.NaN,Height=21,Margin=new Thickness(0,0,19,0),HorizontalAlignment=HorizontalAlignment.Stretch};
        buttons[i]=button;
        var items=new Grid{Width=144};
        items.Children.Add(new Border{Background=data.charts[i].brush,CornerRadius=new CornerRadius(2),Height=4,Width=11,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center});
        items.Children.Add(new TextBlock{Text=labels[i],Margin=new Thickness(17,0,0,0),Foreground=high,FontSize=11.5,VerticalAlignment=VerticalAlignment.Center});
        var num=numbers[i]=new TextBlock{Foreground=data.charts[i].brush,FontSize=11.5,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};
        items.Children.Add(num);button.Content=items;
        button.Click+=(o,e)=>{focus=focus==i?-1:i;Redraw();};
        button.MouseEnter+=(o,e)=>{hover=i;InvalidateVisual();};
        button.MouseLeave+=(o,e)=>{hover=-1;InvalidateVisual();};
        box.Children.Add(button);box.Children.Add(gear);
    }
    public void Select(bool[] shown,bool[] split){
        var next=order.Where(j=>shown[Array.IndexOf(order,j)]&&!split[Array.IndexOf(order,j)]).ToArray();
        if(next.SequenceEqual(active)){pointer=-1;Redraw();return;}
        active=next;focus=hover=-1;pointer=-1;
        foreach(Grid row in legend.Children)row.Children.Clear();
        legend.Children.Clear();

        Grid line=null;int col=0;
        foreach(int j in active){
            if(col==0){
                line=new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition());line.ColumnDefinitions.Add(new ColumnDefinition());
                legend.Children.Add(line);
            }
            line.Children.Add(tiles[j]);Grid.SetColumn(tiles[j],col);col=1-col;
        }
        Redraw();
    }
    static string Format(double v){
        if(v<0)return "—";
        if(v>=1000000)return (v/1000000).ToString("0.#")+"M";
        if(v>=10000)return (v/1000).ToString("0.#")+"k";
        return v.ToString("0.#");
    }
    static string Tick(double v){
        if(v>=1000000)return (v/1000000).ToString("0.##")+"M";
        if(v>=1000)return (v/1000).ToString("0.##")+"k";
        return v.ToString("0.##");
    }
    public static double Limit(double x){
        if(x<=0)return 4;
        var unit=Math.Pow(10,Math.Floor(Math.Log10(x/4.0)));
        foreach(double a in new double[]{1,1.25,1.5,2,2.5,3,4,5,6,8,10})if(4*a*unit>=x)return Math.Max(1,4*a*unit);
        return Math.Max(1,x);
    }
    public double Ceiling(bool right){
        double m=0;
        foreach(var i in active)if(Right(i)==right&&(focus<0||i==focus))
            foreach(var v in data.charts[i].values)if(v.time>=end-30000&&v.rate>m)m=v.rate;
        return Limit(m);
    }
    double LeftEdge{get{return HasLeft?38:10;}}
    double RightEdge{get{return ActualWidth-(HasRight?38:10);}}
    bool Scrub{get{return pointer>=LeftEdge&&pointer<=RightEdge&&end>0&&RightEdge>LeftEdge;}}
    long Target{get{return !Scrub?end:end-(long)Math.Round((RightEdge-pointer)*30000/(RightEdge-LeftEdge));}}
    Series.Data At(int i,long time){
        Series.Data best=null;long diff=720;
        foreach(var v in data.charts[i].values){
            long d=Math.Abs(v.time-time);if(d<diff){diff=d;best=v;}
        }
        return best;
    }
    public void Check(){
        pointer=LeftEdge+(RightEdge-LeftEdge)*0.65;Redraw();
        if(!Scrub||Math.Abs(Target-(end-10500))>1||Ceiling(false)<480||Ceiling(true)<60)throw new Exception("overlay scrub or scaling");
    }
    internal bool AllZero(){return active.All(i=>numbers[i].Text=="0");}
    public void ResetView(){pointer=-1;hover=focus=-1;Redraw();}
    public void Restore(){pointer=-1;Redraw();}
    public void FocusOne(int i){focus=i;Redraw();}
    public void Redraw(){
        if(data.charts[0].values.Count>0)end=data.charts[0].values.Last().time;
        foreach(var i in active){
            var v=Scrub?At(i,Target):null;
            bool empty=v==null||v.rate<0;
            string label=empty?"—":(v.estimate?"预测 ":"")+Format(v.rate);
            if(!Scrub)label=data.nums[i].Text.Replace(" tok/s","").Replace(" KiB/s","").Replace("  "," ");
            numbers[i].Text=label;
            buttons[i].ToolTip=labels[i]+"   ·   "+(Right(i)?"右轴 KiB/s（全机）":"左轴 tok/s")+"\n"+data.notes[i].Text+"\n"+data.rows[i].ToolTip+"\n单击仅查看此项，再次单击返回。";
            tiles[i].Background=focus==i?Paint("#303D4A"):Brushes.Transparent;
            tiles[i].Opacity=focus<0||focus==i?1:0.49;
        }
        InvalidateVisual();
    }
    void Text(DrawingContext dc,string value,double x,double y,Brush color,int align=0,double size=10.5){
        var t=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,face,size,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(t,new Point(x-(align==0?0:align==1?t.Width/2:t.Width),y-t.Height/2));
    }
    protected override void OnRender(DrawingContext dc){
        double l=LeftEdge,r=RightEdge,top=24,b=ActualHeight-23;
        if(r<=l||b<=top||active.Length==0)return;
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        double a=Ceiling(false),c=Ceiling(true);
        bool left=HasLeft&&(focus<0||!Right(focus)),right=HasRight&&(focus<0||Right(focus));
        if(left)Text(dc,"tok/s",1,8,blue,0,11);
        if(right)Text(dc,"KiB/s",ActualWidth-1,8,warm,2,11);
        string heading=Scrub?Stats.Time(Target):focus>=0?labels[focus]+"  ·  再点图例还原":"实线  采样 / 均速     ┄┄  预测";
        Text(dc,heading,ActualWidth/2,8,Scrub?high:dim,1);
        for(int k=0;k<=4;k++){
            double y=b-k*(b-top)/4;
            dc.DrawLine(grid,new Point(l,y),new Point(r,y));
            if(left)Text(dc,Tick(k*a/4),l-6,y,blue,2);
            if(right)Text(dc,Tick(k*c/4),r+6,y,warm);
        }
        for(int k=0;k<=3;k++){
            double x=l+(r-l)*k/3;
            dc.DrawLine(grid,new Point(x,top),new Point(x,b));
            Text(dc,k==3?"现在":"−"+(30-10*k)+"s",x,ActualHeight-9,dim,k==0?0:k==3?2:1);
        }
        dc.PushClip(new RectangleGeometry(new Rect(l-3,top-3,r-l+6,b-top+6)));
        int highlight=focus>=0?focus:hover;
        foreach(int i in active.OrderBy(n=>n==highlight?1:0)){
            if(focus>=0&&i!=focus)continue;
            var curve=data.charts[i];
            var pen=new Pen(curve.brush,i==highlight?2.45:1.7){LineJoin=PenLineJoin.Round};
            var dash=pen.Clone();dash.DashStyle=new DashStyle(new[]{2.2,2.2},0);
            double max=Right(i)?c:a;
            Series.Data prev=null;Point last=new Point();
            dc.PushOpacity(highlight<0||i==highlight?1:0.19);
            foreach(var v in curve.values){
                if(v.rate<0){prev=null;continue;}
                Point pt=new Point(r-(r-l)*(end-v.time)/30000.0,b-(b-top)*v.rate/max);
                if(prev!=null&&v.time-prev.time<1900){
                    if(prev.rate>0||v.rate>0||highlight==i)dc.DrawLine(v.estimate||prev.estimate?dash:pen,last,pt);
                }else if(v.rate>0)dc.DrawEllipse(v.estimate?null:curve.brush,pen,pt,1.25,1.25);
                if(v.time==end&&v.rate>0&&!Scrub)dc.DrawEllipse(v.estimate?null:curve.brush,pen,pt,1.75,1.75);
                prev=v;last=pt;
            }
            dc.Pop();
        }
        if(Scrub){
            dc.DrawLine(new Pen(high,0.85),new Point(pointer,top),new Point(pointer,b));
            foreach(int i in active){
                var v=At(i,Target);
                if(v==null||v.rate<0||(focus>=0&&focus!=i))continue;
                double y=b-(b-top)*v.rate/(Right(i)?c:a);
                dc.DrawEllipse(data.charts[i].brush,new Pen(Paint("#15191F"),1),new Point(pointer,y),3,3);
            }
        }
        dc.Pop();
    }
}

partial class App {
    bool overlayMode=true;
    Overlay overlay;
    void CreateOverlay(){
        overlay=new Overlay(graphs,Find<StackPanel>("Legend"),i=>{
            int j=Array.IndexOf(new[]{0,6,1,2,3,4,5},i);
            split[j]=true;ApplyPanels();
        });
        Find<StackPanel>("Combined").Children.Insert(0,overlay);
        Find<Button>("Together").Click+=(o,e)=>SetView(true);
        Find<Button>("Rows").Click+=(o,e)=>SetView(false);
    }
    void SetView(bool together){
        overlayMode=together;compact=false;ApplyPanels();
    }
    void RefreshOverlay(){
        var merged=Find<Button>("Together");var separate=Find<Button>("Rows");
        merged.Background=overlayMode?ColorOf("#304941"):Brushes.Transparent;
        separate.Background=overlayMode?Brushes.Transparent:ColorOf("#304941");
        merged.Foreground=overlayMode?mint:gray;separate.Foreground=overlayMode?gray:mint;
        Find<StackPanel>("Combined").Visibility=overlayMode?Visibility.Visible:Visibility.Collapsed;
        Find<Grid>("LineKey").Visibility=plots.Visibility=overlayMode?Visibility.Collapsed:Visibility.Visible;
        Find<Border>("Footer").Visibility=!overlayMode&&((shown[5]&&!split[5])||(shown[6]&&!split[6]))?Visibility.Visible:Visibility.Collapsed;
        overlay.Select(shown,split);
    }
}

