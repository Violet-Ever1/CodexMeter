using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;

// Only read desktop routing and session location metadata. All handles are read-only.
class Db : IDisposable {
    const string Lib="winsqlite3.dll";
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] query,int size,out IntPtr stmt,IntPtr tail);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr st);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr st);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr st,int i);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_column_count(IntPtr st);
    IntPtr handle;
    public Db(string file){
        if(sqlite3_open_v2(Encoding.UTF8.GetBytes(file+"\0"),out handle,1,IntPtr.Zero)!=0){ Dispose();throw new IOException("open");}
        sqlite3_busy_timeout(handle,100);
    }
    public List<string[]> Rows(string sql){
        IntPtr st; var rows=new List<string[]>();
        if(sqlite3_prepare_v2(handle,Encoding.UTF8.GetBytes(sql+"\0"),-1,out st,IntPtr.Zero)!=0)throw new IOException("prepare");
        try{
            int rc;
            while((rc=sqlite3_step(st))==100){
                string[] row=new string[sqlite3_column_count(st)];
                for(int i=0;i<row.Length;i++) row[i]=Marshal.PtrToStringUni(sqlite3_column_text16(st,i))??"";
                rows.Add(row);
            }
            if(rc!=101)throw new IOException("step");
            return rows;
        }finally{sqlite3_finalize(st);}
    }
    public void Dispose(){if(handle!=IntPtr.Zero)sqlite3_close(handle);handle=IntPtr.Zero;}
}

class Route {
    public static readonly string Root=Environment.GetEnvironmentVariable("CODEX_HOME")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
    Dictionary<string,string> routes=new Dictionary<string,string>();
    string scope;
    Db cachedDb;
    string version,cachedId;
    readonly Stopwatch lifetime=new Stopwatch();
    public void Release(){
        if(cachedDb!=null)cachedDb.Dispose();
        cachedDb=null;version=null;cachedId=null;
    }
    public bool Fallback;
    public string Current(){
        try{
            if(cachedDb==null||lifetime.ElapsedMilliseconds>60000){
                Release();
                cachedDb=new Db(Path.Combine(Root,".codex-global-state.sqlite"));
                lifetime.Restart();
            }
            // data_version is local to one handle. Never keep a read transaction open.
            string current=cachedDb.Rows("pragma data_version")[0][0];
            if(version==current&&cachedId!=null){Fallback=false;return cachedId;}
            var rows=cachedDb.Rows("select scope,key,value from settings where key in ('desktop-last-route-v1','thread-user-activity-times-v1')");
            if(rows.Count==0)throw new IOException();
            var clocks=new Dictionary<string,long>();
            foreach(var row in rows.Where(x=>x[1]=="thread-user-activity-times-v1")){
                long stamp=0;
                foreach(Match m in Regex.Matches(row[2],@":\s*(\d{13})"))stamp=Math.Max(stamp,long.Parse(m.Groups[1].Value));
                clocks[row[0]]=stamp;
            }
            var next=rows.Where(x=>x[1]=="desktop-last-route-v1").ToDictionary(r=>r[0],r=>r[2]);
            if(next.Count==0)throw new IOException();
            var order=next.Keys.OrderByDescending(x=>clocks.ContainsKey(x)?clocks[x]:0);
            scope=order.FirstOrDefault(x=>!routes.ContainsKey(x)||routes[x]!=next[x])??(scope!=null&&next.ContainsKey(scope)?scope:order.First());
            routes=next;
            var match=Regex.Match(next[scope],@"/local/([A-Fa-f0-9-]{36})");
            Guid guid;
            Fallback=false;
            version=current;
            cachedId=Guid.TryParse(match.Groups[1].Value,out guid)?guid.ToString():"";
            return cachedId;
        }catch{Release();throw;}
    }
    public string Recent(){
        Fallback=true;
        using(var db=new Db(Path.Combine(Root,"state_5.sqlite"))){
            var row=db.Rows("select id from threads where archived=0 and agent_path is null order by updated_at_ms desc limit 1").FirstOrDefault();
            Guid guid;
            return row!=null&&Guid.TryParse(row[0],out guid)?guid.ToString():"";
        }
    }
    public string PathFor(string id){
        using(var db=new Db(Path.Combine(Root,"state_5.sqlite"))){
            var row=db.Rows("select rollout_path from threads where id='"+Guid.Parse(id).ToString()+"'").FirstOrDefault();
            if(row==null)return "";
            string p=Path.GetFullPath(row[0].StartsWith(@"\\?\")?row[0].Substring(4):row[0]);
            return p.StartsWith(Path.Combine(Root,"sessions")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(p).Contains(id)&&p.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase)?p:"";
        }
    }
}

class Tail {
    public Stats stats=new Stats();
    public int Count;
    public long Span,Completed;
    public bool Busy,Short;
    public double Rate {get{return Span>0?Count*1000.0/Span:0;}}
    public long LastWrite;
    long position;
    byte[] remainder=new byte[0];
    static readonly Regex fields=new Regex("\"(content_token_count|started_at_ms|completed_at_ms)\":(\\d+)",RegexOptions.Compiled);
    public void Parse(string s){
        if(!s.StartsWith("{")||s.IndexOf("\"type\":\"event_msg\",\"payload\":{\"type\":\"",StringComparison.Ordinal)<0)return;
        if(s.Contains("\"payload\":{\"type\":\"task_started\""))Busy=true;
        if(s.Contains("\"payload\":{\"type\":\"task_complete\"")||s.Contains("\"payload\":{\"type\":\"turn_aborted\""))Busy=false;
        if(!s.Contains("\"item\":{\"type\":\"AgentMessage\"")||!s.Contains("\"content_token_count\":"))return;
        long start=0,end=0,n=0;
        foreach(Match m in fields.Matches(s)){
            long v;
            if(!long.TryParse(m.Groups[2].Value,out v))continue;
            switch(m.Groups[1].Value){case "content_token_count":n=v;break;case "started_at_ms":start=v;break;case "completed_at_ms":end=v;break;}
        }
        if(n>0&&n<int.MaxValue&&start>0&&end>=start&&end>=Completed){ Short=end-start<150;if(Short)return;Span=end-start;Count=(int)n;Completed=end; }
    }
    public void Poll(string file){
        var info=new FileInfo(file);
        LastWrite=info.LastWriteTimeUtc.Ticks;
        if(info.Length==position)return;
        using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            bool init=position==0||position>f.Length;
            if(init){stats=new Stats();Count=0;Span=Completed=0;Busy=Short=false;remainder=new byte[0];position=0;}
            long end=f.Length;
            // Read backwards in chunks until the last turn and last measured message are found.
            long begin=position;
            if(init){
                begin=end;
                bool turn=false,found=false,oldEnough=false; string cutoff=DateTime.UtcNow.AddSeconds(-61).ToString("yyyy-MM-ddTHH:mm:ss",CultureInfo.InvariantCulture);
                while(begin>0&&end-begin<16777216&&(!turn||!found||!oldEnough||end-begin<1048576)){
                    long old=begin;begin=Math.Max(0,old-131072);
                    var step=Read(f,begin,Math.Min(end,old+96));
                    int index=step.IndexOf("{\"timestamp\":\"",StringComparison.Ordinal);
                    if(index>=0&&index+33<=step.Length&&string.CompareOrdinal(step,index+14,cutoff,0,19)<0)oldEnough=true;
                    turn|=step.Contains("\"payload\":{\"type\":\"task_")||step.Contains("\"payload\":{\"type\":\"turn_aborted\"");
                    found|=step.Contains("\"content_token_count\":");
                }
                if(begin>0)begin=Math.Max(0,begin-262144);
            }
            if(end-begin>16777216){ begin=end-16777216;remainder=new byte[0]; }
            // Split on newline bytes before decoding UTF-8, including split multibyte characters.
            byte[] data=ReadBytes(f,begin,end,remainder);
            int a=0,b;
            // Calibrate using recent input only. Keep cold-load work bounded for image-heavy sessions.
            int warmStart=init?Math.Max(0,data.Length-98304):0;
            int lastTurn=-1;
            if(init){
                byte[] marker=Encoding.ASCII.GetBytes("\"payload\":{\"type\":\"task_started\"");
                for(int q=data.Length-marker.Length;q>=0;q--){
                    if(data[q]!=marker[0])continue;
                    int k=1;while(k<marker.Length&&data[q+k]==marker[k])k++;
                    if(k==marker.Length){lastTurn=q;break;}
                }
            }
            while((b=Array.IndexOf(data,(byte)10,a))>=0){
                if(b-a>0&&data[a]==123){
                    // Read only the event envelope for large irrelevant bodies in old turns.
                    int length=b-a;
                    string row=Encoding.UTF8.GetString(data,a,Math.Min(length,480));
                    bool eventRow=row.Contains("\"type\":\"event_msg\"");
                    bool command=eventRow&&row.Contains("\"type\":\"CommandExecution\"");
                    bool timed=eventRow&&(row.Contains("\"type\":\"Reasoning\"")||row.Contains("\"type\":\"AgentMessage\""));
                    bool usage=row.Contains("\"type\":\"token_usage_record\"");
                    bool result=row.Contains("_call_output\"")||row.Contains("\"type\":\"tool_output\"")||row.Contains("\"role\":\"user\"");
                    stats.live.calibrate=!init||(a>=warmStart&&length<=16384);
                    if(length>480){
                        if(usage||timed||command||row.Contains("\"type\":\"function_call\"")||(result&&(a>=warmStart||a>=lastTurn&&row.Contains("\"type\":\"function_call_output\"")))||eventRow&&row.Contains("\"type\":\"McpToolCall\"")){
                            if((command||timed)&&length>360000)
                                row+=Encoding.UTF8.GetString(data,b-512,512);
                            else row=Encoding.UTF8.GetString(data,a,length);
                        }
                    }
                    stats.Observe(row);
                    if(row.IndexOf("\"type\":\"event_msg\"",0,Math.Min(140,row.Length),StringComparison.Ordinal)>=0)Parse(row);
                }
                a=b+1;
            }
            remainder=new byte[data.Length-a<2097152?data.Length-a:0];
            if(remainder.Length!=0)Buffer.BlockCopy(data,a,remainder,0,remainder.Length);
            position=end;
        }
    }
    static string Read(FileStream f,long start,long end){
        return Encoding.UTF8.GetString(ReadBytes(f,start,end,null));
    }
    static byte[] ReadBytes(FileStream f,long start,long end,byte[] prior){
        int used=prior==null?0:prior.Length,n;
        f.Position=start;byte[] bytes=new byte[(int)(end-start)+used];
        if(used>0)Buffer.BlockCopy(prior,0,bytes,0,used);
        while(used<bytes.Length&&(n=f.Read(bytes,used,bytes.Length-used))>0)used+=n;
        if(used!=bytes.Length)throw new IOException();
        return bytes;
    }
}

class Tokens {
    static Dictionary<string,int> ranks;
    static readonly Encoding latin=Encoding.GetEncoding(28591);
    // o200k_base pre-tokenization, adapted from OpenAI tiktoken (see LICENSE.tiktoken).
    static readonly Regex parts=new Regex(@"[^\r\n\p{L}\p{N}]?[\p{Lu}\p{Lt}\p{Lm}\p{Lo}\p{M}]*[\p{Ll}\p{Lm}\p{Lo}\p{M}]+(?i:'s|'t|'re|'ve|'m|'ll|'d)?|[^\r\n\p{L}\p{N}]?[\p{Lu}\p{Lt}\p{Lm}\p{Lo}\p{M}]+[\p{Ll}\p{Lm}\p{Lo}\p{M}]*(?i:'s|'t|'re|'ve|'m|'ll|'d)?|\p{N}{1,3}| ?[^\s\p{L}\p{N}]+[\r\n/]*|\s*[\r\n]+|\s+(?!\S)|\s+",RegexOptions.Compiled);
    public static void Load(){
        if(ranks!=null)return;
        var dict=new Dictionary<string,int>(200000,StringComparer.Ordinal);
        using(var z=new GZipStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("ranks"),CompressionMode.Decompress))
        using(var r=new BinaryReader(z)){
            for(int i=0;i<199998;i++)dict.Add(latin.GetString(r.ReadBytes(r.ReadByte())),i);
        }
        ranks=dict;
    }
    public static int Count(string s){
        Load();
        int n=0;
        // Per-message fast path. Do not retain text in a global cache.
        var memo=s.Length>=512?new Dictionary<string,int>(StringComparer.Ordinal):null;
        for(Match m=parts.Match(s);m.Success;m=m.NextMatch()){
            if(m.Length==1&&s[m.Index]<128){n++;continue;}
            string text=m.Value;int pieces;
            if(memo!=null&&memo.TryGetValue(text,out pieces)){n+=pieces;continue;}
            bool ascii=true;
            for(int i=0;i<text.Length;i++)if(text[i]>=128){ascii=false;break;}
            string b=ascii?text:latin.GetString(Encoding.UTF8.GetBytes(text));
            pieces=0;
            for(int i=0;i<b.Length;i+=256)pieces+=Piece(b.Substring(i,Math.Min(256,b.Length-i)));
            if(memo!=null&&memo.Count<1024)memo[text]=pieces;
            n+=pieces;
        }
        return n;
    }
    static int Piece(string b){
        if(b.Length<=1||ranks.ContainsKey(b))return 1;
        int[] edges=new int[b.Length+1],cost=new int[b.Length];
        int n=b.Length;
        for(int i=0;i<=n;i++)edges[i]=i;
        for(int i=0;i<n-1;i++)cost[i]=Rank(b,edges,i);
        while(n>1){
            int best=int.MaxValue,k=-1;
            for(int i=0;i<n-1;i++)if(cost[i]<best){best=cost[i];k=i;}
            if(k<0)break;
            Array.Copy(edges,k+2,edges,k+1,n-k-1);
            if(n-k>2)Array.Copy(cost,k+1,cost,k,n-k-2);
            n--;
            if(k>0)cost[k-1]=Rank(b,edges,k-1);
            if(k<n-1)cost[k]=Rank(b,edges,k);
        }
        return n;
    }
    static int Rank(string b,int[] edges,int i){int v;return ranks.TryGetValue(b.Substring(edges[i],edges[i+2]-edges[i]),out v)?v:int.MaxValue;}
}



