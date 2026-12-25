using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using PackFinder;

internal class TransferTests {
    static void Check(bool valid,string label){if(!valid)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static string Hash(byte[] arr){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(arr)).Replace("-","");}
    static Transfer.Reply Memory(byte[] b,long start,long end,bool ranges=true){
        return new Transfer.Reply{Size=b.Length,Partial=ranges,Begin=start,End=end,Data=ranges?new MemoryStream(b,(int)start,(int)(end-start+1),false):new MemoryStream(b,false)};
    }
    static void Print(Transfer t){
        Console.WriteLine("{0} {1}/{2} reuse={3} net={4} retries={5} {6}",t.Phase,t.Received,t.Total,t.Resumed,t.NetworkBytes,t.Retries,t.LastRetry);
    }
    public static void Run(bool remote){
        var token=CancellationToken.None;
        string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"transfer-tests",Guid.NewGuid().ToString("N").Substring(0,9));
        var bytes=new byte[6*1024*1024+131];new Random(7).NextBytes(bytes);
        var e=new Entry{Target="Test.Example",Version="1.0",Url="https://example.invalid/test.msi",Hash=Hash(bytes),OfflineAllowed=true};
        var t=new Transfer(e,dir){RetryDelay=2};int fail=1;
        t.Source=(a,b,c)=>{
            if(b>0&&Interlocked.Exchange(ref fail,0)==1)return Memory(bytes,a,a+8000);
            return Memory(bytes,a,b);
        };
        t.Run(token);
        Check(t.Retries==1&&t.NetworkBytes==bytes.Length&&File.Exists(t.Destination),"short read retry with exact byte offset");
        t.Run(token);Check(t.NetworkBytes==0&&t.Resumed==bytes.Length,"reuse verified file");
        e.Version="2";
        var blocked=new CancellationTokenSource();
        var first=new Transfer(e,dir);
        first.Source=(a,b,c)=>{
            if(a>0){while(first.Received==0&&!c.IsCancellationRequested)Thread.Sleep(5);blocked.Cancel();c.ThrowIfCancellationRequested();}
            return Memory(bytes,a,b);
        };
        try{first.Run(blocked.Token);throw new Exception("pause was ignored");}catch(OperationCanceledException){}
        Check(first.Received>0&&!File.Exists(first.Destination),"pause without publishing installer");
        var second=new Transfer(e,dir);second.Source=(a,b,c)=>Memory(bytes,a,b);
        second.Run(token);
        Check(second.Resumed>0&&second.Resumed+second.NetworkBytes==bytes.Length,"restart and resume saved segments");
        e.Version="3";
        var whole=new Transfer(e,dir);whole.Source=(a,b,c)=>Memory(bytes,0,0,false);whole.Run(token);
        Check(whole.Whole&&File.Exists(whole.Destination),"non-range fallback");
        e.Version="4";e.Hash=new string('0',64);
        var corrupt=new Transfer(e,dir);corrupt.Source=(a,b,c)=>Memory(bytes,a,b);
        try{corrupt.Run(token);throw new Exception("bad digest accepted");}catch(InvalidDataException){}
        Check(!File.Exists(corrupt.Destination),"block bad digest");
        e.Hash="";Check(!Transfer.Eligible(e),"missing hash fallback");
        e.Hash=Hash(bytes);e.OfflineAllowed=false;Check(!Transfer.Eligible(e),"offline restriction");
        if(!remote)return;
        var cc=new Entry{Target="farion1231.CC-Switch",Version="4.0.59",Name="CC Switch"};
        Engine.Details(cc,token);Check(Transfer.Eligible(cc),"CC Switch WinGet metadata");
        var real=new Transfer(cc,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"cc-live"));
        var pause=new CancellationTokenSource();
        var job=Task.Run(()=>real.Run(pause.Token));
        while(!job.IsCompleted){
            if(real.NetworkBytes>300000&&real.Received<real.Total){pause.Cancel();break;}
            Thread.Sleep(60);
        }
        try{job.GetAwaiter().GetResult();}catch(OperationCanceledException){Console.WriteLine("PAUSED");}
        Print(real);
        var resume=new Transfer(cc,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"cc-live"));
        var run=Task.Run(()=>resume.Run(token));
        while(!run.IsCompleted){Print(resume);Thread.Sleep(3000);}
        run.GetAwaiter().GetResult();Print(resume);
        Check(resume.Resumed>0&&File.Exists(resume.Destination)&&resume.Received==23453696,"CC Switch verified after restart");
    }
}
