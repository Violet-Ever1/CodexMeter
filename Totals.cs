using System;
using System.Text.RegularExpressions;
using System.Globalization;

sealed class Totals {
    public readonly long input,cached,output,reason;
    public long Total{get{return input+output;}}
    public long Fresh{get{return input-cached;}}
    public long WithoutCache{get{return Fresh+output;}}
    public Totals(long i,long c,long o,long r){input=i;cached=c;output=o;reason=r;}
    static readonly Regex fields=new Regex(@"""(input_tokens|cached_input_tokens|output_tokens|reasoning_output_tokens)""\s*:\s*(\d+)",RegexOptions.Compiled);
    public static Totals Read(string s,string name){
        int start=s.IndexOf("\""+name+"\":{",StringComparison.Ordinal);
        if(start<0)return null;
        int end=s.IndexOf('}',start);
        if(end<0||end-start>2048)return null;
        long i=-1,c=0,o=-1,r=0;
        foreach(Match m in fields.Matches(s.Substring(start,end-start))){
            long n;if(!long.TryParse(m.Groups[2].Value,out n))return null;
            switch(m.Groups[1].Value){
            case "input_tokens":i=n;break;
            case "cached_input_tokens":c=n;break;
            case "output_tokens":o=n;break;
            case "reasoning_output_tokens":r=n;break;
            }
        }
        if(i<0||o<0||c>i||r>o||i>long.MaxValue-o)return null;
        return new Totals(i,c,o,r);
    }
    public string Detail(){
        return string.Format(CultureInfo.InvariantCulture,
            "输入  {0:N0}    ·    非缓存输入  {1:N0}\n缓存  {2:N0}    ·    命中率  {3:0.##}%\n输出  {4:N0}    ·    其中推理  {5:N0}\n非缓存输入 + 输出  {6:N0}",input,Fresh,cached,100.0*cached/Math.Max(1,input),output,reason,WithoutCache);
    }
}
