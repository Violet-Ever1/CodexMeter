using System;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Web.Script.Serialization;

class Stats {
    public Totals turn,session;
    public long stamp,input,cached,reason,output,wait,thinking,total,cmdEnd,cmdMS;
    long counted=-1;
    string pendingCommand;
    public long cmdTokens {
        get {
            if(pendingCommand!=null){
                try {
                    var str=new JavaScriptSerializer().Deserialize<string>(pendingCommand);
                    if(str!=null&&str.Length<60000)counted=Tokens.Count(str);
                }catch{}
                pendingCommand=null;
            }
            return counted;
        }
    }
    public string exit="—";
    public List<long> recent=new List<long>();
    long begin,first,span;
    bool bad;
    public Live live=new Live();
    List<long[]> spans=new List<long[]>();
    static readonly Regex header=new Regex(@"^.""timestamp"":""([^""]+)""[^{}]*""type"":""(\w+)"",""payload"":\{(?:""type"":""(\w+)"")?",RegexOptions.Compiled);
    static readonly Regex usage=new Regex(@"""usage"":\{([^}]+)\}");
    static readonly Regex times=new Regex(@"""started_at_ms"":(\d+),""completed_at_ms"":(\d+)");
    static long Value(string s,string name){
        var m=Regex.Match(s,"\""+name+"\":(\\d+)");
        long n;return long.TryParse(m.Groups[1].Value,out n)?n:0;
    }
    void Begin(long t){live.Begin(t);spans.Clear();begin=t;first=span=0;bad=false;}
    readonly HashSet<string> received=new HashSet<string>();
    readonly Queue<string> order=new Queue<string>();
    static readonly Regex responseId=new Regex("\\\"response_id\\\":\\\"([^\\\"]{1,180})\\\"");
    public void Observe(string s){
        Match h=header.Match(s,0,Math.Min(330,s.Length));if(!h.Success)return;
        string kind=h.Groups[2].Value,sub=h.Groups[3].Value;
        DateTimeOffset d;
        if(!DateTimeOffset.TryParse(h.Groups[1].Value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out d))return;
        long t=(d.UtcTicks-621355968000000000L)/10000;
        live.Observe(s,kind,sub,t);
        if(kind=="response_item"&&(sub.EndsWith("_call_output")||sub=="tool_output")){Begin(t);return;}
        if(kind=="token_usage_record"){
            var u=usage.Match(s);if(!u.Success)return;
            var id=responseId.Match(s);
            if(id.Success){
                string key=id.Groups[1].Value;
                if(!received.Add(key))return;
                order.Enqueue(key);if(order.Count>128)received.Remove(order.Dequeue());
            }
            turn=Totals.Read(s,"turn_token_usage")??turn;
            session=Totals.Read(s,"thread_token_usage")??session;
            string v=u.Groups[1].Value;
            stamp=t;input=Value(v,"input_tokens");cached=Value(v,"cached_input_tokens");
            reason=Value(v,"reasoning_output_tokens");output=Value(v,"output_tokens");
            thinking=bad?0:span;wait=begin>0&&first>begin?first-begin:0;
            total=begin>0&&t>begin?t-begin:0;live.Finish(this,begin,first,spans);begin=t;first=span=0;bad=false;spans.Clear();return;
        }
        if(kind!="event_msg")return;
        if(sub=="task_started"){turn=new Totals(0,0,0,0);Begin(t);return;}
        if(sub!="item_completed")return;
        if(s.Contains("\"item\":{\"type\":\"UserMessage\"")){Begin(t);return;}
        var pair=times.Match(s,Math.Max(0,s.Length-320));
        long a=pair.Success?long.Parse(pair.Groups[1].Value):0,b=pair.Success?long.Parse(pair.Groups[2].Value):0;
        if(s.Contains("\"item\":{\"type\":\"Reasoning\"")||s.Contains("\"item\":{\"type\":\"AgentMessage\"")){
            if(first==0)first=a;
            if(s.Contains("\"item\":{\"type\":\"Reasoning\"")){
                if(b>a&&a>0){span+=b-a;spans.Add(new[]{a,b});}else bad=true;
            }
        }else if(s.Contains("\"item\":{\"type\":\"CommandExecution\"")){
            cmdEnd=b>0?b:t;cmdMS=a>0&&b>a?b-a:0;counted=-1;pendingCommand=null;
            recent.Add(cmdEnd);recent.RemoveAll(x=>x<cmdEnd-60000);
            var ec=Regex.Match(s,"\"exit_code\":(-?\\d+)",RegexOptions.RightToLeft);
            exit=ec.Success?ec.Groups[1].Value:"—";
            int i=s.IndexOf("\"aggregated_output\":",StringComparison.Ordinal);
            int j=s.LastIndexOf(",\"exit_code\":",StringComparison.Ordinal);
            if(i>=0&&j>i+20&&j-i<350000){
                pendingCommand=s.Substring(i+20,j-i-20);
            }
        }
    }
    public static string Time(long t){return t==0?"—":new DateTime(621355968000000000L+t*10000,DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss");}
    static string Rate(long n,long ms){
        if(ms<150||n<0)return "—";double r=n*1000.0/ms;
        return r>=10000?(r/1000).ToString("0.#")+"k":r.ToString("0.0");
    }
    public string[] Format(){
        long now=(DateTime.UtcNow.Ticks-621355968000000000L)/10000;
        int calls=recent.Count(x=>x>now-60000&&x<=now);
        long fresh=Math.Max(0,input-cached);
        return new[]{
            "上次调用  "+Time(stamp), "tok/s",
            stamp==0?"—":fresh.ToString("N0"),Rate(fresh,wait),
            stamp==0?"—":reason.ToString("N0"),Rate(reason,thinking),
            stamp==0?"—":output.ToString("N0"),Rate(output,total),
            stamp==0?"等待用量记录":string.Format("缓存 {0:N0} / {1:N0}   ·   {2:0.#}%",cached,input,100.0*cached/Math.Max(input,1)),
            "本地命令  "+Time(cmdEnd),calls+" 条 / 分",
            cmdMS==0?"暂无计时":string.Format("{0:0.00} s   ·   退出 {1}",cmdMS/1000.0,exit),
            cmdTokens<0||cmdMS<150?"输出 —":"输出 "+Rate(cmdTokens,cmdMS)+" tok/s",
            string.Format("未缓存输入 / 首段前等待 {0:F3} s（含请求、排队和网络）\n推理 tokens / 推理片段合计 {1:F3} s\n总输出含推理、正文与工具调用 / 调用区间 {2:F3} s\n少于 150 ms 或缺少计时显示 —",wait/1000.0,thinking/1000.0,total/1000.0),
            "命令完成数按最近 60 秒滚动统计。\n上条命令日志文本约 "+(cmdTokens<0?"未知":cmdTokens.ToString("N0"))+" tokens，除以执行时间。\n过长或没有可用文本时省略。"
        };
    }
}
