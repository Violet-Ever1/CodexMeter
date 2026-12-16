using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Linq;
class Test {
    [MTAThread] public static void Main(string[] args){
        if(args.Length==2&&args[0]=="--replay"){Replay.Run(args[1]);return;}if(args.Length>0&&args[0]=="--io"){var io=new LocalIO();for(int i=0;i<8;i++){io.Sample();Console.WriteLine("{0:HH:mm:ss} shell={1} {2:F1} KiB/s cpu {3:F1} CU={4} {5:F1} KiB/s",DateTime.Now,io.count[0],io.rate[0],io.cpu[0],io.count[1],io.rate[1]);Thread.Sleep(1000);}return;}
        if(args.Length>0&&args[0]=="--self-test"){Check();return;}
        try{var r=new Route();var s=r.Current(); if(args.Length>1)s=Guid.Parse(args[1]).ToString();
        Console.WriteLine("route "+s.Substring(Math.Max(0,s.Length-4)));
        var t=new Tail();string path=r.PathFor(s);Console.WriteLine("path length "+path.Length);t.Poll(path);
        Console.WriteLine(string.Join(" | ",t.stats.Format()));var l=t.stats.live; Console.WriteLine("history "+l.Samples+" cu "+l.cuCalls+" img "+l.cuImages+" txt "+l.cuText+" context "+l.cuContext+" pending "+l.pending+" intervals "+l.intervals.Count);Console.WriteLine("state "+t.Busy+" count "+t.Count+" duration "+t.Span+" rate "+t.Rate);
        var timer=Stopwatch.StartNew();
        Console.WriteLine("tokens "+Tokens.Count("hello world")+" "+Tokens.Count("你好，世界")+" "+timer.ElapsedMilliseconds);
        var ui=new Reader();Reader.Debug=true;var m=new Meter();
        for(int i=0;i<(args.Length>0?int.Parse(args[0]):2);i++){
            try{
                var start=timer.ElapsedMilliseconds;
                string text=ui.Sample();
                Console.WriteLine("chars "+(text==null?-1:text.Length)+" rate "+m.Tick(text,timer.ElapsedMilliseconds)+" elapsed "+(timer.ElapsedMilliseconds-start));
                Reader.Debug=false;
            }catch(Exception e){Console.WriteLine(e);ui.Reset();}
            Thread.Sleep(960);
        }
    }catch(Exception e){ Console.WriteLine(e.GetType().Name+" "+e.Message);Environment.ExitCode=1; } }
    static void Assert(bool valid,string label){
        if(!valid){Console.WriteLine("FAIL "+label);Environment.ExitCode=1;}
        else Console.WriteLine("PASS "+label);
    }
    static void Check(){
        var m=new Meter();
        var prog=new Live();
        long moment=Live.Now;
        prog.Observe("{\"output\":\"你好，世界\"}","response_item","custom_tool_call_output",moment);
        Assert(prog.sourceKind=="tool"&&prog.pendingSize==3,"plain string command result");
        prog.Observe("{\"output\":\"hello\"}","response_item","function_call_output",moment);
        Assert(prog.sourceKind=="mcp"&&prog.pendingSize==1,"MCP input classification");
        prog.Observe("{}","event_msg","task_started",moment);
        Assert(prog.sourceKind=="user"&&prog.pendingSize==0,"user request reset");
        var model=new Predictor();
        for(int i=0;i<80;i++)model.Learn("tool",100,300,2000,4500,700,144);
        Assert(model.Count==48&&Math.Abs(model.Estimate("tool",200,1000)[0]-200)<.01,"learn payload overhead and bound history");
        Assert(model.Estimate("tool",100,3100)[1]<0,"first segment censoring");
        Assert(model.Estimate("tool",100,200000)[0]<0,"hard expiration");
        var gate=new System.Threading.ManualResetEventSlim(false);
        int launched=0;
        var cap=new Capture(()=>{int n=System.Threading.Interlocked.Increment(ref launched);if(n==1)gate.Wait();return n.ToString();},()=>{});
        long sample;
        var sw=Stopwatch.StartNew();
        bool held=cap.Poll("a",out sample,20)==null&&cap.Poll("a",out sample,20)==null;
        Assert(held&&sw.ElapsedMilliseconds<500&&launched<=1,"slow UIA bounded, one in flight");
        cap.Poll(null,out sample);gate.Set();
        string reading=cap.Poll("b",out sample,200);
        if(reading==null)reading=cap.Poll("b",out sample,200);
        Assert(reading!=null&&reading!="1","late sample discarded on switch");

        Live sim=new Live();long now=Live.Now;
        var record=new Stats{stamp=now,input=800,cached=600,reason=64,output=140,total=5000,wait=2000,thinking=2000};
        for(int j=0;j<8;j++)sim.Finish(record,now-5000,now-3000,new System.Collections.Generic.List<long[]>{new[]{now-3000,now-1000}});
        sim.Begin(now-1000);
        Assert(sim.Forecast(now,true)[0]==100&&sim.Forecast(now,true)[1]<0,"first second: input forecast");
        Assert(sim.Forecast(now+2000,true)[1]==32&&sim.Forecast(now+2000,false)[1]<0,"reasoning forecast and off switch");
        Assert(sim.intervals.Count==24,"log interval correction");
        sim.Observe("{\"namespace\":\"mcp__cua_repl\",\"call_id\":\"a\"}","response_item","function_call",now-200);
        sim.Observe("{\"call_id\":\"a\",\"output\":[{\"type\":\"input_text\",\"text\":\"hello world\"},{\"type\":\"input_image\"}]}","response_item","function_call_output",now);
        Assert(sim.cuImages==1&&sim.cuText==2&&sim.incoming==2,"CU text, image, no duplicate input");
        long got; bool missed;sim.Drain(out got,out missed);
        Assert(got==2&&!missed&&sim.incoming==0,"intake counter reset");
        sim.Begin(now);sim.Observe("{\"item\":{\"type\":\"Reasoning\"}}","event_msg","item_completed",now);
        Assert(sim.Forecast(now+1000,true)[0]<0,"stop on completed reasoning");
        var sums=new Stats();
        string usageLine="{\"timestamp\":\"2026-12-16T11:10:09.026Z\",\"type\":\"token_usage_record\",\"payload\":{\"response_id\":\"a1\",\"usage\":{\"input_tokens\":10},\"turn_token_usage\":{\"input_tokens\":123,\"cached_input_tokens\":100,\"output_tokens\":30,\"reasoning_output_tokens\":5},\"thread_token_usage\":{\"input_tokens\":3000000000,\"cached_input_tokens\":2900000000,\"output_tokens\":700,\"reasoning_output_tokens\":500}}}";
        sums.Observe(usageLine);sums.Observe(usageLine);
        Assert(sums.turn.Total==153&&sums.turn.WithoutCache==53&&sums.session.Total==3000000700L,"cumulative scopes, cache and reasoning counted once");
        sums.Observe(usageLine.Replace("a1","a2").Replace(":123",":200"));
        Assert(sums.turn.Total==230,"replace cumulative snapshot, no repeated sum");
        sums.Observe("{\"timestamp\":\"2026-12-16T11:10:10.026Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\"}}");
        Assert(sums.turn.Total==0&&sums.session.Total==3000000700L,"new turn clears only turn counter");
        string totalsPath=Path.GetTempFileName();
        try{
            File.WriteAllText(totalsPath,usageLine+"\n");
            var firstRead=new Tail();firstRead.Poll(totalsPath);firstRead.Poll(totalsPath);
            var secondRead=new Tail();secondRead.Poll(totalsPath);
            Assert(secondRead.stats.session.Total==3000000700L&&firstRead.stats.turn.Total==secondRead.stats.turn.Total,"reload or restart preserves totals");
        }finally{File.Delete(totalsPath);}
        var duplicate=new Stats();
        string usage="{\"timestamp\":\"2026-12-16T11:10:09.026Z\",\"type\":\"token_usage_record\",\"payload\":{\"response_id\":\"r1\",\"usage\":{\"input_tokens\":1200,\"output_tokens\":99}}}";
        duplicate.Observe(usage);duplicate.Observe(usage.Replace("1200","888"));
        Assert(duplicate.input==1200,"ignore duplicate usage id");
        Assert(Tokens.Count(string.Concat(Enumerable.Repeat("hello world\n",200)))==600,"repeated ASCII tokenization");
        var stats=new Stats();
        stats.Observe("{\"timestamp\":\"2026-12-16T11:09:58.363Z\",\"type\":\"response_item\",\"payload\":{\"type\":\"custom_tool_call_output\"}}");
        stats.Observe("{\"timestamp\":\"2026-12-16T11:10:03.220Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"item_completed\",\"item\":{\"type\":\"Reasoning\"},\"started_at_ms\":1797419400481,\"completed_at_ms\":1797419403220}}");
        stats.Observe("{\"timestamp\":\"2026-12-16T11:10:09.026Z\",\"type\":\"token_usage_record\",\"payload\":{\"usage\":{\"input_tokens\":84267,\"cached_input_tokens\":83582,\"output_tokens\":305,\"reasoning_output_tokens\":82}}}");
        Assert(stats.input-stats.cached==685&&stats.wait==2118,"fresh input and first-event delay");
        Assert(stats.reason==82&&stats.thinking==2739,"reasoning interval");
        Assert(stats.total==10663&&stats.output==305,"call throughput");
        stats.Observe("{\"timestamp\":\"2026-12-16T11:10:09.437Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"item_completed\",\"item\":{\"type\":\"CommandExecution\",\"aggregated_output\":\"hello world\",\"exit_code\":0},\"started_at_ms\":1797419409027,\"completed_at_ms\":1797419409437}}");
        Assert(stats.cmdTokens==2&&stats.cmdMS==410&&stats.exit=="0"&&stats.recent.Count==1,"command text and duration");
        Assert(Tokens.Count("你好，世界")==3&&Tokens.Count("hello world")==2,"o200k en/zh");
        Assert(m.Tick("",0)==0&&m.Tick("hello world",1000)==2&&m.Tick("hello world again",2000)==1,"one-second samples");
        Assert(m.Tick("hello world again",3000)==0&&m.Tick("changed",4000)==0,"idle and replacement");
        m.Reset();Assert(m.Tick("new chat",5000)==0,"switch resets baseline");
        var t=new Tail();
        string file=Path.GetTempFileName();
        try{
            const string prefix="{\"type\":\"event_msg\",\"payload\":{\"type\":\"";
            const string msg=prefix+"item_completed\",\"item\":{\"type\":\"AgentMessage\"},\"content_token_count\":1405,\"started_at_ms\":1000,\"completed_at_ms\":31627}}\n";
            File.WriteAllText(file,prefix+"task_started\"}}\n"+msg.TrimEnd());
            t.Poll(file);Assert(t.Busy&&t.Count==0,"partial writes");
            File.AppendAllText(file,"\n");t.Poll(file);
            Assert(t.Count==1405&&Math.Abs(45.875-t.Rate)<0.01,"real message timing");
            File.AppendAllText(file,msg.Replace("1000","31626"));t.Poll(file);
            Assert(t.Short&&t.Span==30627,"skip 1 ms sample");
            File.AppendAllText(file,prefix+"task_complete\"}}\n");t.Poll(file);Assert(!t.Busy,"turn complete");
            string line="{\"timestamp\":\"2026-12-16T11:10:09.437Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"item_completed\",\"item\":{\"type\":\"CommandExecution\",\"aggregated_output\":\"你好，世界\",\"exit_code\":0},\"started_at_ms\":1797419409027,\"completed_at_ms\":1797419409437}}\n";
            var bytes=System.Text.Encoding.UTF8.GetBytes(line);
            int cut=Array.IndexOf(bytes,(byte)0xe4)+1;
            using(var fs=File.Open(file,FileMode.Append))fs.Write(bytes,0,cut);
            t.Poll(file);Assert(t.stats.cmdEnd==0,"defer incomplete UTF-8");
            using(var fs=File.Open(file,FileMode.Append))fs.Write(bytes,cut,bytes.Length-cut);
            t.Poll(file);Assert(t.stats.cmdTokens==3,"Chinese command token count across byte boundary");
            var next=new Stats{stamp=Live.Now,total=2000,output=40};
            var io=new LocalIO();
            var settled=new Frame(next,io,true,true,0,true,1000);
            var idle=new Frame(next,io,true,true,0,false,1000);
            Assert(settled.rates[3]==20&&idle.rates[3]<0,"settlement expires next tick");
            next.stamp-=9000;
            Assert(new Frame(next,io,true,true,0,true,1000).rates[3]<0,"ignore delayed usage");
            string env="{\"timestamp\":\"2026-12-16T11:09:58.363Z\",\"type\":\"response_item\",\"payload\":{\"type\":\"";
            string req=env+"function_call\",\"namespace\":\"mcp__cua_repl\",\"arguments\":\""+new string('a',808)+"\",\"call_id\":\"test2026\"}}\n";
            string rep=env+"function_call_output\",\"call_id\":\"test2026\",\"output\":[{\"type\":\"input_text\",\"text\":\"hello world\"},{\"type\":\"input_image\"}]}}\n";
            File.AppendAllText(file,req+rep);t.Poll(file);t.Poll(file);
            Assert(t.stats.live.cuImages==1&&t.stats.live.cuText==2,"long CU call ID pairing and idempotence");
        }finally{File.Delete(file);}
    }
}


