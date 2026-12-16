using System;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;

// One outstanding UI Automation call. A slow provider cannot stall file and process measurements.
sealed class Capture {
    sealed class Reading {
        internal string value;internal long time;
    }
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Func<string> read;readonly Action reset;
    Task<Reading> task;
    string current;
    long epoch,scheduled,workerEpoch=-1;
    public Capture(Reader target):this(target.Sample,target.Reset){}
    internal Capture(Func<string> sample,Action clean){read=sample;reset=clean;}
    void Start(){
        long key=epoch;scheduled=key;
        task=Task.Run(()=>{
            try{
                if(workerEpoch!=key){reset();workerEpoch=key;}
                string data=read();
                return new Reading{value=data,time=clock.ElapsedMilliseconds};
            }catch{workerEpoch=-1;return new Reading{time=clock.ElapsedMilliseconds};}
        });
    }
    public string Poll(string id,out long ms,int timeout=90){
        ms=0;
        if(current!=id){current=id;epoch++;}
        if(task!=null&&task.IsCompleted&&(scheduled!=epoch||id==null))task=null;
        if(id==null)return null;
        bool carried=task!=null;
        if(task==null)Start();
        if(!task.Wait(timeout))return null;
        var result=task.Result;task=null;
        bool valid=scheduled==epoch&&clock.ElapsedMilliseconds-result.time<1250;
        ms=result.time;
        if(carried)Start();
        return valid?result.value:null;
    }
}

