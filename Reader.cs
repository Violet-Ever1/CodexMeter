using System;
using System.Windows.Automation;
using System.Text;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Threading;
using System.IO;
using A=System.Windows.Automation.AutomationElement;

class Reader {
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    IntPtr hwnd;
    A transcript;
    static CacheRequest Cache(bool names){
        var req=new CacheRequest {TreeScope=TreeScope.Subtree,TreeFilter=Condition.TrueCondition};
        req.Add(A.ClassNameProperty);
        req.Add(A.ControlTypeProperty);
        if(names)req.Add(A.NameProperty);
        return req;
    }
    static IEnumerable<A> Children(A a){
        var kids=a.CachedChildren;
        if(kids!=null)foreach(A x in kids)yield return x;
    }
    static IEnumerable<A> Walk(A a){
        yield return a;
        foreach(A b in Children(a))foreach(A x in Walk(b))yield return x;
    }
    static string Cls(A x){try{return x.Cached.ClassName??"";}catch(COMException){return "";}}
    static bool Has(A x,string s){return Cls(x).Contains(s);}
    static IntPtr Window(){
        var result=IntPtr.Zero;
        foreach(var name in new[]{"ChatGPT","Codex"})
        foreach(var p in Process.GetProcessesByName(name))using(p){
            try{
                var h=p.MainWindowHandle;
                if(h==IntPtr.Zero||IsIconic(h))continue;
                var file=p.MainModule.FileName;
                if(file.IndexOf("OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)<0&&name!="Codex")continue;
                if(h==GetForegroundWindow())return h;
                if(result==IntPtr.Zero)result=h;
            }catch{}
        }
        return result;
    }
    public void Reset(){transcript=null;hwnd=IntPtr.Zero;}
    public static bool Debug=false;
    public string Sample(){
        if(hwnd==IntPtr.Zero||!IsWindow(hwnd)||IsIconic(hwnd)){
            Reset();hwnd=Window();
            if(hwnd==IntPtr.Zero)return null;
        }
        if(transcript==null){
            var root=A.FromHandle(hwnd).GetUpdatedCache(Cache(false));
            if(Debug)Console.WriteLine("root nodes "+Walk(root).Count()+" groups "+Walk(root).Count(x=>x.Cached.ControlType==ControlType.Group)+" css "+Walk(root).Count(x=>Cls(x)!="")); var boxes=Walk(root).Where(x=>Has(x,"thread-scroll-container")).ToList();
            if(Debug)Console.WriteLine("scrolls "+boxes.Count+" transcriptContent "+Walk(root).Count(x=>Has(x,"transcriptContent-")));
            if(boxes.Count!=1)return null;
            transcript=boxes[0];
        }
        var tree=transcript.GetUpdatedCache(Cache(true));
        var rows=Walk(tree).Where(x=>Has(x,"transcript-description-color")).SelectMany(Children).SelectMany(Children).ToList();
        if(Debug)Console.WriteLine("elements "+rows.Count+" nodes "+Walk(tree).Count());
        if(rows.Count==0){transcript=null;return null;}
        int lastUser=rows.FindLastIndex(x=>Has(x,"bg-user-message"));
        var sb=new StringBuilder();
        foreach(A node in rows.Skip(lastUser+1)){
            string cls=Cls(node);
            if(cls.Contains("Paragraph-")||cls.Contains("Heading-")||cls.Contains("List-")||
               cls.Contains("TableContainer-")||cls.Contains("CodeBlock-")||cls.Contains("Blockquote-")||cls.Contains("markdown"))
                {Append(node,sb,true);sb.AppendLine();}
        }
        return sb.ToString();
    }
    static void Append(A x,StringBuilder sb,bool inText){
        string cls=Cls(x);
        var type=x.Cached.ControlType;
        if(type==ControlType.Button||type==ControlType.Edit||type==ControlType.StatusBar||type==ControlType.ToolBar||
           cls.Contains("sr-only")||cls.Contains("activity-header")||cls.Contains("bg-user-message")||cls.Contains("text-tertiary"))return;
        bool block=cls.StartsWith("Paragraph-")||cls.Contains("CodeContent-")||cls.Contains("ListItem-")||cls.Contains("Heading-")||cls.Contains("TableCell-")||cls.Contains("markdown");
        if(type==ControlType.Text&&inText&&!string.IsNullOrEmpty(x.Cached.Name)){sb.Append(x.Cached.Name);return;}
        int n=sb.Length;
        foreach(A b in Children(x))Append(b,sb,block||inText);
        if(block&&!inText&&sb.Length>n)sb.Append('\n');
    }
}

class Meter {
    string before;
    long last;
    public void Reset(){before=null;last=0;}
    public double Tick(string now,long ms){
        var prior=before;long dt=ms-last;before=now;last=ms;
        if(now==null||prior==null||dt<300||dt>3000||now==prior)return 0;
        prior=prior.TrimEnd('\r','\n');now=now.TrimEnd('\r','\n');
        int k=0;
        while(k<prior.Length&&k<now.Length&&prior[k]==now[k])k++;
        if(k<prior.Length-12||now.Length<=prior.Length||now.Length-k>1800)return 0;
        int at=Math.Max(0,k-48);
        int extra=Tokens.Count(now.Substring(at))-Tokens.Count(prior.Substring(at));
        return extra>0&&extra*1000.0/dt<=450?extra*1000.0/dt:0;
    }
}


