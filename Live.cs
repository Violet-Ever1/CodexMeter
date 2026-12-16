using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Text;

// Windows process counters only. Do not access command lines or process memory.
class LocalIO {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Entry {
        public uint size,usage,pid;
        public UIntPtr heap;
        public uint module,threads,parent;
        public int priority;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string name;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Counts { public ulong reads,writes,other,read,write,extra; }
    [DllImport("kernel32.dll")]static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool Process32FirstW(IntPtr snap,ref Entry e);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool Process32NextW(IntPtr snap,ref Entry e);
    [DllImport("kernel32.dll")]static extern bool GetProcessIoCounters(IntPtr h,out Counts c);
    [DllImport("kernel32.dll")]static extern bool GetProcessTimes(IntPtr h,out long start,out long exit,out long kernel,out long user);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint flags,bool inherit,uint pid);
    struct Value {public long birth,clk;public ulong bytes;}
    Dictionary<uint,Value> old=new Dictionary<uint,Value>();
    Stopwatch watch=Stopwatch.StartNew();
    long previous;
    public double[] rate=new double[2],cpu=new double[2];
    public int[] count=new int[2];
    public bool ok;
    static int Group(Entry e, Dictionary<uint,Entry> all){
        bool shell=false;
        for(int level=0;level<12;level++){
            string n=e.name;
            if(n=="codex-computer-use.exe"||n=="codex-computer-use-swift.exe")return 1;
            if(n=="codex.exe")return shell?0:-1;
            if(n=="pwsh.exe"||n=="powershell.exe"||n=="cmd.exe"||n=="bash.exe"||n=="wsl.exe")shell=true;
            if(e.parent==0||!all.TryGetValue(e.parent,out e))break;
        }
        return -1;
    }
    public void Sample(){
        ok=false;
        Array.Clear(rate,0,2);Array.Clear(cpu,0,2);Array.Clear(count,0,2);
        var snap=CreateToolhelp32Snapshot(2,0);
        if(snap==new IntPtr(-1))return;
        var all=new Dictionary<uint,Entry>();
        try{
            Entry x=new Entry();x.size=(uint)Marshal.SizeOf(typeof(Entry));
            if(!Process32FirstW(snap,ref x))return;
            do{x.name=x.name.ToLowerInvariant();all[x.pid]=x;}while(Process32NextW(snap,ref x));
        }finally{CloseHandle(snap);}
        var next=new Dictionary<uint,Value>();
        long now=watch.ElapsedMilliseconds,utc=DateTime.UtcNow.ToFileTimeUtc();
        long dt=now-previous;
        foreach(var e in all.Values){
            int group=Group(e,all);if(group<0)continue;
            var h=OpenProcess(0x1000,false,e.pid);if(h==IntPtr.Zero)continue;
            try{
                Counts io;long birth,end,k,u;
                if(!GetProcessIoCounters(h,out io)||!GetProcessTimes(h,out birth,out end,out k,out u))continue;
                Value val=new Value{birth=birth,bytes=io.write+(group==1?io.read:0),clk=k+u};
                count[group]++;
                next[e.pid]=val;
                Value last;
                if(!old.TryGetValue(e.pid,out last)||last.birth!=birth){
                    if(utc-birth>dt*10000)continue;
                    last=new Value();
                }
                if(dt<200||dt>3500||previous==0||val.bytes<last.bytes)continue;
                rate[group]+=(val.bytes-last.bytes)*1000.0/(dt*1024);
                cpu[group]+=Math.Max(0,(val.clk-last.clk)/(100.0*dt));
            }finally{CloseHandle(h);}
        }
        ok=previous!=0&&dt>=200&&dt<=3500;old=next;previous=now;
    }
}

class Segment {
    public long start,end;
    public double value;
    public int row;
}
class Live {
    readonly Predictor model=new Predictor();
    public string sourceKind="user";
    public int Support {get{return model.Support;}}
    public bool calibrate;
    readonly HashSet<string> cua=new HashSet<string>();
    public long since,cuCalls,cuImages,cuText,cuMs,cuUnknown,cuStart,lastResult,cuContext;
    public int cuMatched;
    public long textTime, incoming, pendingSize;
    public int skip;
    
    public void Drain(out long amount,out bool missed){
        amount=incoming;missed=skip>0;incoming=0;skip=0;
    }
    public bool pending,seen,cuReady;
    public List<Segment> intervals=new List<Segment>();
    public static long Now {get{return (DateTime.UtcNow.Ticks-621355968000000000L)/10000;}}
    static readonly Regex callId=new Regex("\"call_id\":\"([a-zA-Z0-9_-]+)\"");
    static readonly Regex inputText=new Regex(@"""type"":""input_text"",""text"":(""(?>[^""\\]+|\\.)*"")");
    static readonly Regex image=new Regex(@"""type"":""input_image""");
    public static int CountText(string s,out bool incomplete){
        incomplete=false;
        if(s.Length>6000000){incomplete=true;return 0;}
        int sum=0;
        if(s.Contains("\"output\":\"")){
            var match=Regex.Match(s,@"""output"":(""(?>[^""\\]+|\\.)*"")");
            if(match.Success){
                if(match.Groups[1].Length>100000){incomplete=true;return 0;}
                try{
                    var txt=new JavaScriptSerializer().Deserialize<string>(match.Groups[1].Value);
                    if(txt.Length>48000){incomplete=true;return 0;}
                    return Tokens.Count(txt);
                }catch{incomplete=true;return 0;}
            }
        }
        foreach(Match m in inputText.Matches(s)){
            try{
                if(m.Groups[1].Length>100000){incomplete=true;continue;}
                string t=new JavaScriptSerializer().Deserialize<string>(m.Groups[1].Value);
                if(t.Length>48000){incomplete=true;continue;}
                sum+=Tokens.Count(t);
            }catch{incomplete=true;}
        }
        return sum;
    }
    public void Observe(string s,string kind,string sub,long t){
        if(kind=="event_msg"){
            if(sub=="task_started"){
                sourceKind="user";pendingSize=0;textTime=0;cuCalls=cuImages=cuText=cuMs=cuUnknown=cuStart=cuContext=lastResult=cuMatched=0;
                cua.Clear();cuReady=true;
            }
            if(sub=="task_complete"||sub=="turn_aborted"){pending=false;cuStart=0;}
            if(sub=="item_completed"){
                if(s.Contains("\"item\":{\"type\":\"Reasoning\"")||s.Contains("\"item\":{\"type\":\"AgentMessage\""))seen=true;
                if(s.Contains("\"item\":{\"type\":\"McpToolCall\"")&&s.Contains("\"server\":\"cua_repl\"")){
                    cuCalls++;
                    var m=Regex.Match(s.Substring(Math.Max(0,s.Length-250)),@"""started_at_ms"":(\d+),""completed_at_ms"":(\d+)");
                    if(m.Success)cuMs+=Math.Max(0,long.Parse(m.Groups[2].Value)-long.Parse(m.Groups[1].Value));
                    cuStart=0;
                }
            }
        }
        if(kind!="response_item")return;
        if(sub=="custom_tool_call"||sub=="function_call"){
            pending=false;
            if(sub=="function_call"&&s.Contains("\"namespace\":\"mcp__cua_repl\"")){
                string id=callId.Match(s).Groups[1].Value;
                if(id!="")cua.Add(id);cuStart=t;
            }
        }
        bool isInput=sub.EndsWith("_call_output")||sub=="tool_output"||(sub=="message"&&s.Contains("\"role\":\"user\""));
        bool shortText=false;
        int supplied=-1;
        if(isInput)sourceKind=sub=="message"?"user":sub=="function_call_output"?"mcp":"tool";
        if(isInput&&(calibrate||t>=Now-6000)){
            supplied=CountText(s,out shortText);
            if(t>=Now-6000){
                if(shortText)skip++;
                incoming+=supplied;
            }
            textTime=t;
            pendingSize=shortText?0:supplied;
        }
        if(sub=="function_call_output"&&cua.Count>0&&cua.Remove(callId.Match(s).Groups[1].Value)){
            cuImages+=image.Matches(s).Count;
            bool incomplete=shortText;cuText+=supplied<0?CountText(s,out incomplete):supplied;
            if(incomplete)cuUnknown++;
            cuStart=0;lastResult=t;
        }
    }
    public void Begin(long t){if(t-textTime>500)pendingSize=0;since=t;pending=true;seen=false;}
    void Mark(int row,long a,long b,double rate){
        if(a<=0||b<=a||b-a<150||b<Now-65000||rate<0)return;
        intervals.Add(new Segment{row=row,start=a,end=b,value=rate});
        intervals.RemoveAll(x=>x.end<Now-65000);
    }
    public void Finish(Stats s,long begin,long first,List<long[]> reasoning){
        pending=false;
        long fresh=Math.Max(0,s.input-s.cached);
        if(lastResult!=0&&s.stamp>=lastResult){cuContext+=fresh;cuMatched++;lastResult=0;}
        if(s.total>=150)Mark(2,begin,s.stamp,s.output*1000.0/s.total);
        if(s.wait>=150)Mark(0,begin,first,1000.0*fresh/s.wait);
        if(s.thinking>=150)foreach(var z in reasoning)Mark(1,z[0],z[1],s.reason*1000.0/s.thinking);
        long firstSpan=reasoning.Count>0&&reasoning[0][0]==first?reasoning[0][1]-first:0;
        model.Learn(sourceKind,pendingSize,fresh,s.wait,s.thinking,firstSpan,s.reason);
    }
    public double[] Forecast(long time,bool enabled){
        if(!enabled||!pending||seen)return new[]{-1.0,-1.0};
        return model.Estimate(sourceKind,pendingSize,time-since);
    }
    public int Samples {get{return model.Count;}}
}
