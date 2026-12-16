using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

class Series : FrameworkElement {
    public class Data {public long time;public double rate;public bool estimate;}
    public readonly List<Data> values=new List<Data>();
    public readonly Brush brush; Brush soft;
    Pen solid,dash,grid;
    public Series(Brush b){
        brush=b;
        soft=new LinearGradientBrush(((SolidColorBrush)b).Color,Colors.Transparent,90){Opacity=0.23};
        solid=new Pen(b,1.55){LineJoin=PenLineJoin.Round};
        dash=new Pen(b,1.55){DashStyle=new DashStyle(new[]{2.2,2.2},0)};
        grid=new Pen(new SolidColorBrush(Color.FromRgb(47,55,65)),1){DashStyle=DashStyles.Dot};
        Height=26;Margin=new Thickness(0,2,0,2);ClipToBounds=true;
    }
    public void Reset(){values.Clear();}
    public void Add(long time,double rate,bool predicted,List<Segment> spans,int row){
        if(values.Count==0&&row>=0)for(int k=30;k>0;k--)values.Add(new Data{time=time-1000*k,rate=-1});
        values.RemoveAll(v=>v.time<time-30000||v.time>=time);
        values.Add(new Data{time=time,rate=rate,estimate=predicted});
        if(row>=0&&spans!=null){
            foreach(var seg in spans.Where(z=>z.row==row&&z.end>time-31000)){
                foreach(var v in values)if(v.time<time&&((v.time>=seg.start&&v.time<=seg.end)||(seg.end-seg.start<1000&&v.time>=seg.end&&v.time<seg.end+550))){
                    v.rate=seg.value;v.estimate=false;
                }
            }
        }
        InvalidateVisual();
    }
    public void RemovePredictions(){
        foreach(var v in values)if(v.estimate){v.rate=0;v.estimate=false;}
    }
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth-4,h=ActualHeight-3;
        if(w<2||h<2||values.Count==0)return;
        dc.DrawLine(grid,new Point(0,h/2),new Point(w+4,h/2));
        dc.DrawLine(grid,new Point(0,h),new Point(w+4,h));
        double max=Math.Max(1,values.Max(v=>v.rate));
        long end=values.Last().time;
        Data prev=null;Point previous=new Point();
        foreach(var v in values){
            if(v.rate<0){prev=null;continue;}
            var pt=new Point(2+w*(1-(end-v.time)/30000.0),h-(h-3)*v.rate/max);
            if(prev!=null&&v.time-prev.time<1900){
                if(!prev.estimate&&!v.estimate){
                    StreamGeometry g=new StreamGeometry();
                    using(var c=g.Open()){
                        c.BeginFigure(new Point(previous.X,h),true,true);
                        c.LineTo(previous,false,false);c.LineTo(pt,false,false);c.LineTo(new Point(pt.X,h),false,false);
                    }
                    dc.DrawGeometry(soft,null,g);
                }
                dc.DrawLine(prev.estimate||v.estimate?dash:solid,previous,pt);
            }else if(v.rate>0)dc.DrawEllipse(brush,null,pt,1.7,1.7);
            if(v.time==end&&v.rate>0)dc.DrawEllipse(v.estimate?null:brush,solid,pt,2,2);
            prev=v;previous=pt;
        }
    }
}
class Graphs {
    public readonly Series[] charts=new Series[7];
    public readonly TextBlock[] nums=new TextBlock[7],notes=new TextBlock[7];
    public readonly StackPanel[] rows=new StackPanel[7];
    public Graphs(StackPanel box){
        string[] names={"可见回复","新输入","推理","总输出","命令写入 · 全机","Computer Use · 全机","文本入队"};
        string[] colors={"#65E8C3","#639CFF","#BEA3FF","#F6DD73","#FF953D","#FF91B2","#4EDFF7"};
        foreach(int j in new[]{0,6,1,2,3,4,5}){
            var b=(Brush)new BrushConverter().ConvertFromString(colors[j]);
            var stack=rows[j]=new StackPanel();
            var head=new Grid{Height=21};
            head.Children.Add(new TextBlock{Text=names[j],FontSize=12.5,VerticalAlignment=VerticalAlignment.Center,Foreground=b,FontWeight=FontWeights.SemiBold});
            nums[j]=new TextBlock{FontSize=12.5,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            head.Children.Add(nums[j]);stack.Children.Add(head);
            charts[j]=new Series(b);stack.Children.Add(charts[j]);
            notes[j]=new TextBlock{FontSize=11,Foreground=(Brush)new BrushConverter().ConvertFromString("#ADBBC9"),TextTrimming=TextTrimming.CharacterEllipsis};
            stack.Children.Add(notes[j]);
            box.Children.Add(new Border{BorderBrush=(Brush)new BrushConverter().ConvertFromString("#2A333D"),BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(0,4,0,5),Child=stack});
        }
    }
    static string Number(double n){return n>=10000?(n/1000).ToString("0.#")+"k":n.ToString("0.#");}
    public void CancelForecast(){
        for(int i=1;i<=2;i++){
            var last=charts[i].values.LastOrDefault();
            if(last!=null&&last.estimate){last.estimate=false;last.rate=0;charts[i].InvalidateVisual();}
            nums[i].Text="0 tok/s";
        }
    }
    public void Draw(Snapshot s,bool reset){
        var vals=s.stats??new Stats().Format();
        var f=s.frame??new Frame();
        for(int i=0;i<7;i++){
            if(reset)charts[i].Reset();
            if(f.newStamp&&i>=1&&i<=3)charts[i].RemovePredictions();
            double n=f.rates[i];
            bool forecast=i>0&&i<3&&n>0;
            // Keep the live edge at zero during known pauses. Missing samples remain gaps.
            double plot=n;
            if(i==1||i==2)plot=n>0?n:0;
            if(i==3)plot=0; // usage is backfilled at its own interval, never at receipt time
            if(i==0&&s.current==0&&s.state=="空闲")plot=0;
            if(s.frame==null||s.state=="采样延迟")plot=-1;
            charts[i].Add(f.time,plot,forecast,f.spans,i==1?0:i==2?1:i==3?2:-1);
            string rate=n<=0?"0":Number(n);
            nums[i].Text=(forecast?"预测  ":i==3&&n>0?"结算  ":"")+rate+(i<4||i==6?" tok/s":" KiB/s");

        }
        notes[0].Text=s.current>0?"可见文字增量 · 每秒估算":s.state;
        notes[6].Text=f.inflow+"   ·   含工具返回，不含图片";
        rows[6].ToolTip=f.inflowHelp;
        notes[1].Text=f.rates[1]>0?"未缓存输入 · 历史预测":"暂无输入预测";
        notes[2].Text=f.stage;
        notes[3].Text=f.rates[3]>0?"新结算  "+vals[6]+" tokens（含推理）":"等待新用量 · 历史均速见曲线";
        notes[4].Text=vals[10]+"   ·   全机 Shell 进程写入";
        notes[5].Text=f.cu;
        rows[0].ToolTip=s.count>0?string.Format("最近完成于 {0} · {1:N0} tokens / {2:F2} s · {3:F1} tok/s",Stats.Time(s.completed),s.count,s.seconds,s.rate):"当前会话可见正文的新增量。采样间隔约一秒。";
        for(int i=1;i<=3;i++)rows[i].ToolTip=vals[0]+"   ·   "+vals[2*i]+" tokens   ·   "+vals[2*i+1]+" tok/s\n"+(i==1?vals[8]+"\n":"")+vals[13]+"\n"+f.help;
        rows[4].ToolTip=vals[9]+" · "+vals[11]+" · "+vals[12]+"\n"+f.ioHelp+"\n"+vals[14];
        rows[5].ToolTip=f.cuHelp;
    }
}

