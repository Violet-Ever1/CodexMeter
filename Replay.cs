using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;

// Numeric input only. Rolling one-step comparisons against v4.1. No future counts are given to either model.
class Replay {
    class Call {
        public int session;
        public string kind;
        public long wait,ms,fresh,reason,size,first;
        public Call(string line){
            var a=line.Split(',');
            session=int.Parse(a[0]);kind=a[1];wait=long.Parse(a[2]);ms=long.Parse(a[3]);
            fresh=long.Parse(a[4]);reason=long.Parse(a[5]);size=long.Parse(a[6]);first=long.Parse(a[7]);
        }
    }
    static double[] Old(List<Call> history,Call c,long age){
        var result=new[]{0.0,0.0};long left=Math.Max(0,age-1000);
        var alive=history.Where(x=>x.wait+x.ms>=left).ToList();
        if(alive.Count<3)return result;
        double size=c.size>0?c.size:history.Select(x=>x.fresh).OrderBy(x=>x).ElementAt(history.Count/2);
        foreach(var h in alive){
            result[0]+=size*1000/h.wait*Math.Max(0,Math.Min(age,h.wait)-left)/(age-left)/alive.Count;
            result[1]+=h.reason*1000.0/h.ms*Math.Max(0,Math.Min(age,h.wait+h.ms)-Math.Max(left,h.wait))/(age-left)/alive.Count;
        }
        return result;
    }
    public static void Run(string path){
        foreach(bool test in new[]{false,true}){
            int n=0,used=0;
            double[] err=new double[4];var active=new int[4];var nonzero=new double[4];
            foreach(var group in File.ReadLines(path).Select(x=>new Call(x)).GroupBy(x=>x.session)){
                var model=new Predictor();
                var hist=new List<Call>();int i=0;
                foreach(var c in group){
                    bool eval=(i++>=(int)(group.Count()*.7))==test;
                    if(eval&&hist.Count>=4&&(c.ms>=150||c.ms==0)){
                        used++;
                        for(long age=500;age<c.wait+c.first;age+=1000){
                            long l=Math.Max(0,age-1000);
                            double[] target={c.fresh*1000.0/c.wait*Math.Max(0,Math.Min(age,c.wait)-l)/(age-l),
                                c.ms==0?0:c.reason*1000.0/c.ms*Math.Max(0,Math.Min(age,c.wait+c.first)-Math.Max(l,c.wait))/(age-l)};
                            var old=Old(hist,c,age);
                            var pred=model.Estimate(c.kind,c.size,age);
                            for(int j=0;j<4;j++){
                                double actual=target[j%2],guess=j<2?old[j]:Math.Max(0,pred[j%2]);
                                double ae=Math.Abs(actual-guess);err[j]+=ae;
                                if(actual>0){active[j]++;nonzero[j]+=ae;}
                            }
                            n++;
                        }
                    }
                    if(c.ms>=150&&c.reason>0){
                        hist.Add(c);if(hist.Count>48)hist.RemoveAt(0);
                        model.Learn(c.kind,c.size,c.fresh,c.wait,c.ms,c.first,c.reason);
                    }
                }
            }
            Console.WriteLine("{0} calls={1} intervals={2} (old in/reason, new in/reason)",test?"holdout":"development",used,n);
            Console.WriteLine("MAE "+string.Join(" ",err.Select(x=>(x/Math.Max(n,1)).ToString("F3",CultureInfo.InvariantCulture))));
            Console.WriteLine("MAE when active "+string.Join(" ",nonzero.Select((x,j)=>(x/Math.Max(1,active[j])).ToString("F3",CultureInfo.InvariantCulture))));
        }
    }
}
