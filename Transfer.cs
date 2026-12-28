using System;
using System.IO;
using System.Net;
using System.Text;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PackFinder {
internal sealed class Transfer {
    readonly Uri uri;
    readonly string digest, cache;
    internal readonly string Destination;
    internal long Received, Total, NetworkBytes, Resumed;
    internal int Retries, Connections;
    internal volatile string Phase="正在连接", LastRetry="";
    internal volatile bool Whole;
    const int MB=1048576;
    internal static bool Eligible(Entry e) {
        return e.OfflineAllowed && e.Url!=null && e.Url.StartsWith("https://",StringComparison.OrdinalIgnoreCase) &&
            Engine.Web(e.Url)!=null && Regex.IsMatch(e.Hash??"", @"\A[a-fA-F0-9]{64}\z") &&
                Regex.IsMatch(new Uri(e.Url).AbsolutePath,@"(?i)\.(exe|msi|msix|msixbundle|appx|appxbundle|zip|msu|7z|apk|ipa)$");
    }
    static string SafePart(string str,int max){
        string s=Regex.Replace(str??"",@"[^\p{L}\p{N}._+\- ]","_").Trim(' ','.');
        if(s.Length>max)s=s.Substring(0,max).TrimEnd(' ','.');
        if(s==""||Regex.IsMatch(s,@"^(?:CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)",RegexOptions.IgnoreCase))s="pkg_"+s;
        return s;
    }
    internal Transfer(Entry e,string root){
        if(!Eligible(e))throw new InvalidOperationException("该安装包需要使用 WinGet 下载。");
        // Framework binaries built with the Windows compiler can default to legacy TLS.
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        uri=new Uri(e.Url);digest=e.Hash.ToLowerInvariant();
        var dir=Path.Combine(Path.GetFullPath(root),SafePart(e.Target,57)+"-"+SafePart(e.Version,30));
        string raw=Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
        string file=SafePart(Path.GetFileNameWithoutExtension(raw),86)+Path.GetExtension(uri.AbsolutePath);
        Destination=Path.Combine(dir,file);
        cache=Path.Combine(dir,".pf-"+digest.Substring(0,24));
        if(Destination.Length>235 || cache.Length>220)throw new IOException("保存路径过长，请选择层级较少的文件夹。");
    }
    internal class Reply:IDisposable {
        internal Stream Data;
        internal long Size,Begin,End;
        internal bool Partial;
        internal IDisposable Http, Registration;
        public void Dispose(){if(Registration!=null)Registration.Dispose();if(Data!=null)Data.Dispose();if(Http!=null)Http.Dispose();}
    }
    internal Func<long,long,CancellationToken,Reply> Source {get;set;}
    Reply Request(long start,long end,CancellationToken ct){
        if(Source!=null)return Source(start,end,ct);
        Uri next=uri;
        for(int hop=0;hop<9;hop++){
            ct.ThrowIfCancellationRequested();
            if(next.Scheme!=Uri.UriSchemeHttps || next.UserInfo.Length>0)throw new InvalidDataException("拒绝不安全的下载跳转。");
            var req=(HttpWebRequest)WebRequest.Create(next);
            req.AllowAutoRedirect=false;req.Timeout=16000;req.ReadWriteTimeout=15000;
            req.ServicePoint.ConnectionLimit=Math.Max(6,req.ServicePoint.ConnectionLimit);
            req.UserAgent="PackFinder/1.1 (Windows)";
            req.Headers["Accept-Encoding"]="identity";
            if(start>=0)req.AddRange(start,end);
            var reg=ct.Register(()=>req.Abort());
            HttpWebResponse response=null;
            try{
                response=(HttpWebResponse)req.GetResponse();
                int code=(int)response.StatusCode;
                if(code>=300&&code<400){
                    string location=response.Headers["Location"];
                    if(String.IsNullOrWhiteSpace(location))throw new InvalidDataException("下载跳转缺少目标地址。");
                    next=new Uri(next,location);reg.Dispose();response.Close();continue;
                }
                var r=new Reply{Http=response,Registration=reg,Size=response.ContentLength,Partial=code==206};
                if(code==206){
                    var m=Regex.Match(response.Headers["Content-Range"]??"",@"^bytes (\d+)-(\d+)/(\d+)$",RegexOptions.IgnoreCase);
                    if(!m.Success||!long.TryParse(m.Groups[1].Value,out r.Begin)||!long.TryParse(m.Groups[2].Value,out r.End)||!long.TryParse(m.Groups[3].Value,out r.Size)||
                       r.Begin!=start||r.End!=end||r.Size<=r.End||(response.ContentLength>=0 && response.ContentLength!=end-start+1))
                        throw new InvalidDataException("服务器返回了不一致的文件范围，已停止写入。");
                }else if(code!=200)throw new WebException("下载服务响应 HTTP "+code);
                r.Data=response.GetResponseStream();return r;
            }catch{reg.Dispose();if(response!=null)response.Close();throw;}
        }
        throw new InvalidDataException("下载地址跳转次数过多。");
    }
    static void CheckDir(string dir){
        Directory.CreateDirectory(dir);
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("下载子目录指向其他位置，请更换保存目录。");
    }
    static long Existing(string file){
        if(!File.Exists(file))return 0;
        var fi=new FileInfo(file);
        if((fi.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("检测到文件链接，请更换下载位置。");
        return fi.Length;
    }
    static string Digest(string path,CancellationToken ct){
        using(var hash=SHA256.Create())
        using(var stream=File.OpenRead(path)){
            byte[] data=new byte[128*1024];int n;
            while((n=stream.Read(data,0,data.Length))>0){
                ct.ThrowIfCancellationRequested();hash.TransformBlock(data,0,n,data,0);
            }
            hash.TransformFinalBlock(data,0,0);
            return BitConverter.ToString(hash.Hash).Replace("-","").ToLowerInvariant();
        }
    }
    // Write the internet zone before the verified file gets an installer extension.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    void MarkOrigin(string path){
        using(var handle=CreateFile(path+":Zone.Identifier",0x40000000,0,IntPtr.Zero,2,0,IntPtr.Zero)){
            if(handle.IsInvalid){
                int err=Marshal.GetLastWin32Error();
                if(err==123||err==50||err==1||err==87)return; // No NTFS streams on FAT / exFAT.
                throw new IOException("无法写入下载来源标记，系统错误 "+err);
            }
            using(var s=new FileStream(handle,FileAccess.Write)){
                var b=Encoding.UTF8.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl="+uri.GetLeftPart(UriPartial.Path)+"\r\n");
                s.Write(b,0,b.Length);
            }
        }
    }
    internal int RetryDelay=1000;
    void Retry(Action<int> work,CancellationToken ct){
        for(int attempt=0;;attempt++){
            ct.ThrowIfCancellationRequested();
            try{work(attempt);return;}
            catch(Exception ex){
                ct.ThrowIfCancellationRequested();
                string why=ex.Message;
                WebException we=ex as WebException;
                if(we!=null){
                    var resp=we.Response as HttpWebResponse;
                    if(resp!=null){
                        int code=(int)resp.StatusCode;resp.Dispose();
                        if(code==404||code==410||code==401||code==403)throw new InvalidDataException("发布地址不可用 (HTTP "+code+")，可重新搜索或尝试 WinGet。");
                        why="HTTP "+code;
                    }else if(we.Status==WebExceptionStatus.Timeout)why="连接超时";
                }else if(!(ex is TimeoutException))throw;
                if(attempt>=4)throw new IOException("连续重试后仍未完成。"+why);
                Interlocked.Increment(ref Retries);LastRetry=why;
                ct.WaitHandle.WaitOne(RetryDelay*(1<<attempt));
            }
        }
    }
    internal static long Step(long size){
        return Math.Max(2L*MB,((size/(256L*MB))+1)*MB);
    }
    void Receive(Reply r,string file,long wanted,int attempt,CancellationToken ct){
        var b=new byte[65536];
        long nbytes=0,periodBytes=0;
        var period=Stopwatch.StartNew();
        using(var writer=new FileStream(file,FileMode.Append,FileAccess.Write,FileShare.Read)){
            while(wanted<0||nbytes<wanted){
                ct.ThrowIfCancellationRequested();
                int n;
                try{n=r.Data.Read(b,0,wanted<0?b.Length:(int)Math.Min((long)b.Length,wanted-nbytes));}
                catch(IOException ex){throw new TimeoutException("下载流中断",ex);}
                if(n==0){
                    if(nbytes<wanted)throw new TimeoutException("连接提前中断");
                    break;
                }
                writer.Write(b,0,n);
                Interlocked.Add(ref Received,n);Interlocked.Add(ref NetworkBytes,n);
                nbytes+=n;periodBytes+=n;
                if(!Whole&&period.Elapsed.TotalSeconds>15&&nbytes<wanted){
                    if(attempt<2&&periodBytes/period.Elapsed.TotalSeconds<8192)throw new TimeoutException("速度过低，正在重连");
                    period.Restart();periodBytes=0;
                }
            }
        }
    }
    void Single(Reply first,string file,CancellationToken ct){
        Whole=true;Phase="单连接下载";Connections=1;
        Retry(attempt=>{
            using(var r=attempt==0&&first!=null?first:Request(-1,-1,ct)){
                if(r.Partial)throw new InvalidDataException("未能获取完整文件。");
                Total=r.Size;Interlocked.Exchange(ref Received,0);
                if(File.Exists(file)){Existing(file);File.Delete(file);}
                Receive(r,file,r.Size,attempt,ct);
                if(Total<=0)Total=Received;
            }
        },ct);
    }
    class Part{internal long Start,Length;internal string FileName;}
    void Segments(List<Part> parts,CancellationToken ct){
        Phase="分段下载";
        var missing=parts.Where(p=>Existing(p.FileName)<p.Length).ToList();
        Connections=Math.Min(4,missing.Count);
        if(Connections==0)return;
        int next=-1;Exception fault=null;
        using(var linked=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            var token=linked.Token;
            var workers=Enumerable.Range(0,Connections).Select(i=>Task.Factory.StartNew(()=>{
                try{
                    int idx;
                    while((idx=Interlocked.Increment(ref next))<missing.Count){
                        var piece=missing[idx];
                        Retry(attempt=>{
                            long offset=Existing(piece.FileName);
                            if(offset==piece.Length)return;
                            using(var r=Request(piece.Start+offset,piece.Start+piece.Length-1,token)){
                                if(!r.Partial||r.Size!=Total)throw new InvalidDataException("服务器的分段响应发生变化，请重新查询版本。");
                                Receive(r,piece.FileName,piece.Length-offset,attempt,token);
                            }
                        },token);
                    }
                }catch(Exception ex){if(Interlocked.CompareExchange(ref fault,ex,null)==null)linked.Cancel();}
                finally{Interlocked.Decrement(ref Connections);}
            },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
            Task.WaitAll(workers);
            ct.ThrowIfCancellationRequested();
            if(fault!=null)throw fault;
        }
    }
    internal void Run(CancellationToken ct){
        Phase="正在准备";LastRetry="";Retries=Connections=0;Whole=false;
        Total=Received=NetworkBytes=Resumed=0;
        CheckDir(Path.GetDirectoryName(Destination));
        if(File.Exists(Destination)){
            Phase="正在核对已有文件";Total=Existing(Destination);
            if(Digest(Destination,ct)!=digest)throw new IOException("已有同名文件，但校验值不同。未覆盖，请换一个保存位置。");
            Resumed=Received=Total;Phase="文件已存在，校验通过";return;
        }
        CheckDir(cache);
        string mutex=Path.Combine(cache,"task.lock");
        string temp=Path.Combine(cache,"complete.part");
        Existing(mutex);
        using(var guard=new FileStream(mutex,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
            Phase="正在连接下载源";
            List<Part> parts=new List<Part>();
            Reply first=null;
            try{
                Retry(i=>{
                    try{first=Request(0,0,ct);}
                    catch(WebException ex){
                        var resp=ex.Response as HttpWebResponse;
                        if(resp==null||((int)resp.StatusCode!=416&&(int)resp.StatusCode!=400))throw;
                        resp.Dispose();first=Request(-1,-1,ct);
                    }
                },ct);
                if(!first.Partial){Single(first,temp,ct);first=null;}
                else{
                    Total=first.Size;first.Dispose();first=null;
                    var step=Step(Total);
                    for(long start=0;start<Total;start+=step){
                        var p=new Part{Start=start,Length=Math.Min(step,Total-start),FileName=Path.Combine(cache,start+".part")};
                        long count=Existing(p.FileName);
                        if(count>p.Length){File.Delete(p.FileName);count=0;}
                        Resumed+=count;parts.Add(p);
                    }
                    Received=Resumed;
                    Segments(parts,ct);
                    ct.ThrowIfCancellationRequested();
                    Phase="正在合并分段";
                    if(File.Exists(temp)){Existing(temp);File.Delete(temp);}
                    using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        foreach(var p in parts){
                            ct.ThrowIfCancellationRequested();
                            if(Existing(p.FileName)!=p.Length)throw new IOException("分段长度异常，已阻止保存。");
                            using(var input=File.OpenRead(p.FileName))input.CopyTo(output);
                        }
                    }
                }
            }finally{if(first!=null)first.Dispose();}
            ct.ThrowIfCancellationRequested();Phase="正在校验 SHA256";Connections=0;
            if(Existing(temp)!=Total||Digest(temp,ct)!=digest){
                File.Delete(temp);
                foreach(var p in parts)File.Delete(p.FileName);
                Received=Resumed=0;
                throw new InvalidDataException("SHA256 不匹配，已丢弃本次下载数据。请重新搜索并核对版本。");
            }
            ct.ThrowIfCancellationRequested();
            MarkOrigin(temp);
            File.Move(temp,Destination);
            Phase="下载完成，校验通过";
            foreach(var p in parts){try{File.Delete(p.FileName);}catch(IOException){}}
        }
        try{Directory.Delete(cache,false);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
}
