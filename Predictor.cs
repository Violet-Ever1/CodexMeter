using System;
using System.Linq;
using System.Collections.Generic;

// Per-session online estimator. Only past completed, timed calls enter the rolling window.
sealed class Predictor {
    sealed class Example {
        public string kind;
        public long wait,duration,reason,first,fresh,payload;
    }
    struct Pair {
        public double value,weight;
        public Pair(double v,double w){value=v;weight=w;}
    }
    readonly List<Example> recent=new List<Example>(49);
    public int Count {get{return recent.Count;}}
    public int Support {get;private set;}
    public void Learn(string kind,long payload,long fresh,long wait,long duration,long first,long reason){
        if(wait<150||wait>=30000||duration<150||duration>=180000||reason<=0||fresh<0)return;
        recent.Add(new Example{kind=kind,wait=wait,duration=duration,first=Math.Max(0,Math.Min(duration,first)),
            fresh=fresh,payload=payload,reason=reason});
        if(recent.Count>48)recent.RemoveAt(0);
    }
    static double Median(List<long> a){
        if(a.Count==0)return 0;
        a.Sort();return (a[(a.Count-1)/2]+a[a.Count/2])*0.5;
    }
    double Size(string kind,long payload){
        var counts=new List<long>();
        foreach(var r in recent)if(r.kind==kind){
            if(payload>0){if(r.payload>0)counts.Add(Math.Max(0,r.fresh-r.payload));}
            else counts.Add(r.fresh);
        }
        if(payload>0)return payload+(counts.Count>=3?Math.Min(900,Median(counts)):0);
        if(counts.Count==0)foreach(var r in recent)counts.Add(r.fresh);
        return Median(counts);
    }
    static double Robust(List<Pair> values,double mix){
        values.Sort((a,b)=>a.value.CompareTo(b.value));
        double w=0,acc=0,median=0;
        foreach(var p in values){w+=p.weight;acc+=p.weight*p.value;}
        double left=w/2;
        foreach(var p in values){left-=p.weight;if(left<=0){median=p.value;break;}}
        double value=(1-mix)*acc/w+mix*median;
        return value<0.05?-1:Math.Round(value,4);
    }
    public double[] Estimate(string kind,long payload,long age){
        Support=0;
        var result=new[]{-1.0,-1.0};
        if(age<=0||age>120000||Count<4)return result;
        double size=Size(kind,payload);
        long start=Math.Max(0,age-1000);
        var input=new List<Pair>();var thought=new List<Pair>();
        for(int i=Count-1;i>=0;i--){
            var p=recent[i];
            // The current first item has not finished yet. Match only surviving first items.
            if(p.wait+p.first<age)continue;
            double w=Math.Pow(0.5,(Count-1-i)/16.0)*(p.kind==kind?1:.5);
            w/=1+.65*Math.Abs(Math.Log((size+100)/(p.fresh+100)));
            var before=Math.Max(0,Math.Min(age,p.wait)-start);
            var during=Math.Max(0,Math.Min(age,p.wait+p.first)-Math.Max(start,p.wait));
            input.Add(new Pair(size*1000.0/Math.Max(400,p.wait)*before/(age-start),w));
            thought.Add(new Pair(p.reason*1000.0/p.duration*during/(age-start),w));
        }
        Support=input.Count;
        if(Support<2)return result;
        result[0]=Robust(input,.15);
        result[1]=Robust(thought,.35);
        return result;
    }
}

