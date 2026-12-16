using System;
using System.Collections.Generic;
using System.Linq;
class Frame{
    public long time=Live.Now;
    public bool newStamp;
    public double[] rates={-1,-1,-1,-1,-1,-1,-1};
    public string inflow="等待文本",inflowHelp=""; public string help="",stage="等待样本",ioHelp="",cuHelp="",cu="本轮暂无记录",detail="等待会话";
    public List<Segment> spans;
    public Frame(){}
    public Frame(Stats s,LocalIO io,bool enabled,bool canSee,double textRate,bool updated,long delta){
        var live=s.live;
        var p=live.Forecast(time,enabled);
        rates[0]=canSee?textRate:-1;
        rates[1]=p[0];rates[2]=p[1];
        if(io.ok){rates[4]=io.rate[0];rates[5]=io.rate[1];}
        long tokens;bool missed;
        live.Drain(out tokens,out missed);
        if(delta>=300&&delta<=3200&&!missed)rates[6]=tokens*1000.0/delta;
        inflow=missed?"长文本未计入":delta<300||delta>3200?"建立采样基线":"本秒入队约 "+tokens.ToString("N0")+" tok";
        inflowHelp="本地提交给模型的用户文字和工具返回（含 CU 文字），按日志到达时分词。图片不直接折算。\n这是输入到达率，与服务端处理速度不同。跳过超长数据。";
        newStamp=updated;
        if(updated&&s.stamp>0&&time>=s.stamp&&time-s.stamp<1800&&s.total>=150)
            rates[3]=s.output*1000.0/s.total;
        live.intervals.RemoveAll(x=>x.end<time-31000);
        if(updated||delta>3200)spans=new List<Segment>(live.intervals);
        int n=live.Samples;
        stage=!enabled?"无当前预测":n<4?"积累样本 "+n+"/4":live.pending&&!live.seen?
              "首段等待 "+Math.Max(0,(time-live.since)/1000.0).ToString("0.0")+" s":live.pending?"片段已返回":"历史样本 "+n;
        if(live.cuStart!=0)stage="CU 执行 "+Math.Max(0,(time-live.cuStart)/1000.0).ToString("0.0")+" s";
        if(enabled&&live.pending&&!live.seen&&n>=4)stage="匹配 "+live.Support+" / "+n+" 段 · "+Math.Max(0,(time-live.since)/1000.0).ToString("0.0")+" s";
        help="按会话内最近 "+n+" 个有时长记录的历史样本，结合请求类型、输入规模和时间加权。首段尚未结束时才预测，至少需要 4 条历史及 2 条匹配样本。无法获取服务端逐秒计数。\n实线按日志计时区间均摊。输入包含排队和传输等待。";
        ioHelp=string.Format("全机 Codex Shell 进程树写入（文件、管道等），含并行会话。可见进程 {0}，CPU {1:F1}%（单核）。\n下方为当前会话的完成记录，两种单位不可换算。",io.count[0],io.cpu[0]);
        cu=string.Format("{0}  {1} 次  ·  {2} 图  ·  文本约 {3:N0} tok{4}",live.cuReady?"本轮":"已读",live.cuCalls,live.cuImages,live.cuText,live.cuUnknown>0?"+":"");
        detail=string.Format("CU  {0:F1} s   ·   CPU {1:F0}%     命令 CPU {2:F0}%",(live.cuMs+(live.cuStart==0?0:Math.Max(0,time-live.cuStart)))/1000.0,io.cpu[1],io.cpu[0]);
        cuHelp=string.Format("全机 Computer Use 进程树总读写（含后台活动）。CPU 按单核为 100%。\n下方仅统计当前会话的工具调用、返回图片和可辨识文本，跳过超长结果 {0} 个。\nCU 返回后的 {1} 次调用合计新增 {2:N0} 输入 tokens（含其他上下文）。\n图片未单独折算，工具返回已包含在后续输入中，不重复计费。",live.cuUnknown,live.cuMatched,live.cuContext);
    }
}

