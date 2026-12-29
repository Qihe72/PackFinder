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
    readonly Uri officialUri;
    readonly DirectLink direct;
    internal Entry Inspection;
    internal string ReferenceLabel{get{return sourceLabel;}}
    readonly string expectedPublisher;
    internal bool ForcedSingle{get{return direct!=null&&(!direct.Ranges||(digest==null&&direct.Tag==null));}}
    readonly Uri mirrorUri;
    Uri uri;
    readonly string digest, cache, originFile, sourceLabel;
    internal readonly string Destination;
    internal readonly string MirrorSource;
    internal long Received, Total, NetworkBytes, Resumed;
    internal int Retries, Connections;
    internal volatile int PeakConnections;
    internal volatile string Phase="正在连接", LastRetry="";
    internal volatile bool Whole;
    internal const int DefaultMaxConnections=4;
    internal static readonly int[] AllowedConcurrency=new int[]{4,8,16};
    int maxConnections=DefaultMaxConnections;
    bool useMirror;
    internal static int NormalizeMaxConnections(int value){
        if(value<=4)return 4;
        if(value<=8)return 8;
        return 16;
    }
    internal int MaxConnections {
        get{return maxConnections;}
        set{maxConnections=NormalizeMaxConnections(value);}
    }
    internal bool IsExperimentalConcurrency {
        get{return maxConnections>=16;}
    }
    internal bool HasMirror {get{return mirrorUri!=null;}}
    internal bool UseMirror {
        get{return useMirror&&mirrorUri!=null;}
        set{useMirror=value&&mirrorUri!=null;uri=useMirror?mirrorUri:officialUri;}
    }
    internal string ActiveHost {get{return uri.IdnHost;}}
    internal string ActiveSourceLabel {
        get{return UseMirror?(String.IsNullOrEmpty(MirrorSource)?"可信镜像":MirrorSource)+" · "+uri.IdnHost+"（"+sourceLabel+"校验）":sourceLabel+" · "+uri.IdnHost;}
    }
    const int MB=1048576;
    internal static bool Eligible(Entry e) {
        return e.OfflineAllowed && e.Url!=null && e.Url.StartsWith("https://",StringComparison.OrdinalIgnoreCase) &&
            Engine.Web(e.Url)!=null && Regex.IsMatch(e.Hash??"", @"\A[a-fA-F0-9]{64}\z") &&
                Regex.IsMatch(new Uri(e.Url).AbsolutePath,@"(?i)\.(exe|msi|msix|msixbundle|appx|appxbundle|zip|msu|7z|apk|ipa)$");
    }
    internal static bool EligibleMirror(Entry e) {
        if(!Eligible(e)||e.Risk||String.IsNullOrWhiteSpace(e.MirrorUrl))return false;
        var candidate=Sources.ResolveMirror(e.Url,e.Hash);
        return candidate!=null&&candidate.Enabled&&String.Equals(candidate.Url,e.MirrorUrl,StringComparison.Ordinal);
    }
    static string SafePart(string str,int max){
        string s=Regex.Replace(str??"",@"[^\p{L}\p{N}._+\- ]","_").Trim(' ','.');
        if(s.Length>max)s=s.Substring(0,max).TrimEnd(' ','.');
        if(s==""||Regex.IsMatch(s,@"^(?:CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)",RegexOptions.IgnoreCase))s="pkg_"+s;
        return s;
    }
    internal Transfer(Entry e,string root){
        direct=e.Direct;
        if(direct!=null&&(direct.Final.AbsoluteUri!=e.Url||direct.Size<=0||DirectLink.Parse(e.Url)==null||
            (e.Hash!=null&&VerificationPolicy.NormalizeSha256(e.Hash)==null)))throw new InvalidDataException("直链参数无效。");
        if(direct==null&&!Eligible(e))throw new InvalidOperationException("该安装包需要使用 WinGet 下载。");
        // Framework binaries built with the Windows compiler can default to legacy TLS.
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        expectedPublisher=e.ExpectedPublisher;
        sourceLabel=direct!=null?(DirectLink.OfficialFile(direct.Final)?"官网路径 · 文件待验真":"用户直链 · 来源待核实")+(direct.Proxied?" · 虚拟 DNS":"")+(e.Hash==null?" · 无参考摘要":" · 手动参考摘要"):e.IsWinget?"WinGet 清单":e.Channel=="GitHub"?"GitHub 发布页":"来源记录";
        officialUri=new Uri(e.Url);
        if(EligibleMirror(e)){
            mirrorUri=new Uri(e.MirrorUrl);
            MirrorSource=e.MirrorSource;
        }
        // Official first by default; mirror only when explicitly enabled.
        useMirror=e.UseMirror&&mirrorUri!=null;
        uri=useMirror?mirrorUri:officialUri;
        digest=VerificationPolicy.NormalizeSha256(e.Hash);
        var dir=Path.Combine(Path.GetFullPath(root),SafePart(e.Target,57)+"-"+SafePart(e.Version,30));
        string raw=direct!=null?direct.Name:Path.GetFileName(Uri.UnescapeDataString(officialUri.AbsolutePath));
        string file=SafePart(Path.GetFileNameWithoutExtension(raw),86)+Path.GetExtension(raw);
        Destination=Path.Combine(dir,file);
        cache=Path.Combine(dir,".pf-"+(direct==null?digest:direct.Key(digest)).Substring(0,24));
        originFile=Path.Combine(cache,"origin.txt");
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
        WaitForHost(ct);
        if(Source!=null)return Source(start,end,ct);
        Uri next=uri;
        for(int hop=0;hop<9;hop++){
            ct.ThrowIfCancellationRequested();
            if(next.Scheme!=Uri.UriSchemeHttps || next.UserInfo.Length>0)throw new InvalidDataException("拒绝不安全的下载跳转。");
            var req=(HttpWebRequest)WebRequest.Create(next);
            if(direct!=null)DirectLink.CheckHost(next,req);
            if(direct!=null&&direct.Tag!=null)req.Headers["If-Match"]=direct.Tag;
            req.AllowAutoRedirect=false;req.Timeout=16000;req.ReadWriteTimeout=15000;
            req.ServicePoint.ConnectionLimit=Math.Max(Adaptive?Math.Max(6,maxConnections+2):6,req.ServicePoint.ConnectionLimit);
            req.UserAgent="PackFinder/1.1 (Windows)";
            req.Headers["Accept-Encoding"]="identity";
            if(start>=0)req.AddRange(start,end);
            var reg=ct.Register(()=>req.Abort());
            HttpWebResponse response=null;
            try{
                response=(HttpWebResponse)req.GetResponse();
                int code=(int)response.StatusCode;
                if(code>=300&&code<400){
                    if(direct!=null)throw new InvalidDataException("下载地址发生跳转，请重新检测来源。");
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
                if(direct!=null){
                    DirectLink.ValidateBody(response);
                    if(r.Size!=direct.Size||(direct.Tag!=null&&response.Headers["ETag"]!=direct.Tag))
                        throw new InvalidDataException("文件标识或大小已变，请重新检测链接。");
                }
                r.Data=response.GetResponseStream();return r;
            }catch(WebException ex){
                reg.Dispose();
                var error=ex.Response as HttpWebResponse;
                if(error==null)throw;
                using(error){
                    int status=(int)error.StatusCode;
                    if(start>=0&&(status==416||status==400))throw new RangeLost();
                    if(status==429||status==503)
                        throw new Busy(RetryAfter(error.Headers["Retry-After"],DateTimeOffset.UtcNow),"HTTP "+status);
                    if(status!=408&&status!=500&&status!=502&&status!=504)
                        throw new InvalidDataException("下载地址不可用 (HTTP "+status+")，请核对版本或尝试 WinGet。");
                    throw new TimeoutException("HTTP "+status);
                }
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
                var b=Encoding.UTF8.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl="+uri.GetLeftPart(direct==null?UriPartial.Path:UriPartial.Authority)+"\r\n");
                s.Write(b,0,b.Length);
            }
        }
    }
    internal int RetryDelay=1000;
    internal bool Adaptive=true;
    internal volatile bool RangeConfirmed;
    volatile int limit;
    readonly Random jitter=new Random();
    readonly Stopwatch clock=Stopwatch.StartNew();
    long cooldown;
    sealed class RangeLost:Exception {}
    sealed class Deferred:Exception {}
    internal sealed class Busy:Exception {
        internal readonly int Delay;
        internal Busy(int delay,string reason):base(reason){Delay=delay;}
    }
    internal static int RetryAfter(string header,DateTimeOffset now){
        long seconds;DateTimeOffset time;
        if(long.TryParse(header,out seconds)&&seconds>=0)return (int)Math.Min(seconds,121)*1000;
        if(DateTimeOffset.TryParseExact(header,"r",System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal,out time))
            return (int)Math.Min(121000,Math.Max(0,Math.Ceiling((time-now).TotalMilliseconds)));
        return 0;
    }
    internal int CooldownSeconds{get{return (int)Math.Max(0,(Interlocked.Read(ref cooldown)-clock.ElapsedMilliseconds+999)/1000);}}
    void WaitForHost(CancellationToken ct){
        for(;;){
            ct.ThrowIfCancellationRequested();
            long left=Interlocked.Read(ref cooldown)-clock.ElapsedMilliseconds;
            if(left<=0)return;
            ct.WaitHandle.WaitOne((int)left);
        }
    }
    void Retry(Action<int> work,CancellationToken ct,bool segment=false,int startAttempt=0){
        for(int attempt=startAttempt;;attempt++){
            ct.ThrowIfCancellationRequested();
            try{work(attempt);return;}
            catch(Exception ex){
                ct.ThrowIfCancellationRequested();
                var busy=ex as Busy;
                var web=ex as WebException;
                string why=ex.Message;
                if(web!=null){
                    if(web.Status==WebExceptionStatus.TrustFailure||web.Status==WebExceptionStatus.SecureChannelFailure||
                       web.Status==WebExceptionStatus.ProtocolError)throw;
                    why=web.Status==WebExceptionStatus.Timeout?"连接超时":"网络连接中断 ("+web.Status+")";
                }else if(busy==null&&!(ex is TimeoutException))throw;
                if(busy!=null&&busy.Delay>120000)throw new IOException(why+"，请稍后再试。");
                if(attempt>=4)throw new IOException("连续重试后仍未完成，"+why+(Whole?"。需要从头下载。":"。可稍后继续。"));
                int delay=RetryDelay*(1<<attempt);
                lock(jitter){
                    delay+=jitter.Next(1+delay/3);
                    if(segment)limit=Math.Max(1,limit/2);
                    if(busy!=null){
                        delay=Math.Max(delay,busy.Delay);
                        Interlocked.Exchange(ref cooldown,Math.Max(cooldown,clock.ElapsedMilliseconds+delay));
                    }
                }
                Interlocked.Increment(ref Retries);LastRetry=why;
                ct.WaitHandle.WaitOne(delay);ct.ThrowIfCancellationRequested();
                if(segment&&attempt==1)throw new Deferred();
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
        Whole=true;RangeConfirmed=false;Phase="单连接整包下载";Connections=1;Resumed=0;
        Retry(attempt=>{
            using(var r=attempt==0&&first!=null?first:Request(-1,-1,ct)){
                if(r.Partial)throw new InvalidDataException("未能获取完整文件。");
                if(Total>0&&r.Size>0&&Total!=r.Size)throw new InvalidDataException("文件大小已变化，请重新查询版本。");
                Total=r.Size;Interlocked.Exchange(ref Received,0);
                if(File.Exists(file)){Existing(file);File.Delete(file);}
                Receive(r,file,r.Size,attempt,ct);
                if(Total<=0)Total=Received;
            }
        },ct);
    }
    class Part{internal long Start,Length;internal string FileName;}
    void Fetch(Part piece,CancellationToken token,int attempt){
        long offset=Existing(piece.FileName);
        if(offset==piece.Length)return;
        using(var r=Request(piece.Start+offset,piece.Start+piece.Length-1,token)){
            if(!r.Partial)throw new RangeLost();
            if(r.Size!=Total)throw new InvalidDataException("文件大小已变化，请重新查询版本。");
            Receive(r,piece.FileName,piece.Length-offset,attempt,token);
        }
    }
    void Segments(List<Part> parts,CancellationToken ct){
        Phase="分段下载";
        var missing=parts.Where(p=>Existing(p.FileName)<p.Length).ToList();
        var deferred=new List<Part>();
        int target=Adaptive?maxConnections:1;
        limit=Connections=Math.Min(target,missing.Count);
        if(Connections>PeakConnections)PeakConnections=Connections;
        if(Connections==0)return;
        int next=-1;Exception fault=null;
        using(var linked=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            var token=linked.Token;
            var workers=Enumerable.Range(0,Connections).Select(i=>Task.Factory.StartNew(()=>{
                try{
                    int idx;
                    while(i<limit&&(idx=Interlocked.Increment(ref next))<missing.Count){
                        var piece=missing[idx];
                        try{Retry(attempt=>Fetch(piece,token,attempt),token,true);}
                        catch(Deferred){lock(deferred)deferred.Add(piece);}
                    }
                }catch(Exception ex){if(Interlocked.CompareExchange(ref fault,ex,null)==null)linked.Cancel();}
                finally{Interlocked.Decrement(ref Connections);}
            },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
            Task.WaitAll(workers);
            ct.ThrowIfCancellationRequested();
            if(fault!=null)throw fault;
        }
        if(deferred.Count==0)return;
        Phase="单连接补下载";Connections=1;
        try{
            foreach(var piece in deferred)Retry(attempt=>Fetch(piece,ct,attempt),ct,false,2);
        }finally{Connections=0;}
    }
    internal void Run(CancellationToken ct){
        Phase="正在准备";LastRetry="";Retries=Connections=PeakConnections=0;Whole=RangeConfirmed=false;
        Total=Received=NetworkBytes=Resumed=0;
        CheckDir(Path.GetDirectoryName(Destination));
        if(File.Exists(Destination)){
            if(direct!=null)throw new IOException("同名文件已存在，请选择其他目录。");
            Phase="正在核对已有文件";Total=Existing(Destination);
            if(Digest(Destination,ct)!=digest)throw new IOException("已有同名文件，但校验值不同。未覆盖，请换一个保存位置。");
            Resumed=Received=Total;Phase="文件已存在，校验通过";return;
        }
        CheckDir(cache);
        string mutex=Path.Combine(cache,"task.lock");
        string temp=Path.Combine(cache,"complete.part");
        Existing(mutex);
        using(var guard=new FileStream(mutex,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
            // Prevent mixing partial segments from two different origins (or legacy P0 cache when switching to mirror).
            string currentOrigin=direct==null?uri.GetLeftPart(UriPartial.Path):direct.Key(digest);
            Existing(originFile);
            // Failure to clear a stale segment must stop the switch, never mix sources.
            string prior=File.Exists(originFile)?File.ReadAllText(originFile,Encoding.UTF8):null;
            Action discard=()=>{
                Received=Resumed=0;
                foreach(var oldPart in Directory.GetFiles(cache,"*.part")){
                    if(!Regex.IsMatch(Path.GetFileName(oldPart),@"\A(?:[0-9]+|complete)\.part\z"))continue;
                    Existing(oldPart);File.Delete(oldPart);
                }
            };
            if(prior!=currentOrigin)discard();
            File.WriteAllText(originFile,currentOrigin,Encoding.UTF8);
            Phase="正在连接下载源";
            List<Part> parts=new List<Part>();
            Reply first=null;
            try{
                Retry(i=>{
                    try{first=ForcedSingle?Request(-1,-1,ct):Request(0,0,ct);}
                    catch(RangeLost){first=Request(-1,-1,ct);}
                },ct);
                if(!first.Partial){Single(first,temp,ct);first=null;}
                else{
                    RangeConfirmed=true;Total=first.Size;first.Dispose();first=null;
                    var step=Step(Total);
                    for(long start=0;start<Total;start+=step){
                        var p=new Part{Start=start,Length=Math.Min(step,Total-start),FileName=Path.Combine(cache,start+".part")};
                        long count=Existing(p.FileName);
                        if(count>p.Length){File.Delete(p.FileName);count=0;}
                        Resumed+=count;parts.Add(p);
                    }
                    Received=Resumed;
                    try{Segments(parts,ct);}
                    catch(RangeLost){
                        ct.ThrowIfCancellationRequested();
                        LastRetry="服务器停止支持分段";Retries++;
                        Single(null,temp,ct);
                    }
                    if(!Whole){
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
                }
            }catch(InvalidDataException){discard();throw;}finally{if(first!=null)first.Dispose();}
            ct.ThrowIfCancellationRequested();Phase="正在校验 SHA256";Connections=0;
            if(direct!=null){
                Inspection=new Entry{Target=temp,Name=direct.Name,Type="本地",ExpectedHash=digest,ExpectedPublisher=expectedPublisher,Bytes=Total,Source=DirectLink.OfficialFile(direct.Final)?"官网":"用户直链",Risk=!DirectLink.OfficialFile(direct.Final)};
                PackageInspector.Verify(Inspection,ct,direct.Name);
            }
            if(Existing(temp)!=Total||(direct!=null&&Total!=direct.Size)||(digest!=null&&(direct==null?Digest(temp,ct):Inspection.Hash)!=digest)){
                discard();
                throw new InvalidDataException("SHA256 不匹配，已丢弃本次下载数据。请重新搜索并核对版本。");
            }
            ct.ThrowIfCancellationRequested();
            if(Inspection!=null&&(Inspection.SignatureInfo.Status==SignatureStatus.Invalid||Inspection.RiskInfo.Codes.Contains(RiskCode.PublisherMismatch))){
                discard();
                throw new InvalidDataException("签名无效或发布者未匹配，已丢弃分片。请从官网重新获取。");
            }
            MarkOrigin(temp);
            File.Move(temp,Destination);
            Phase=direct==null?"下载完成，校验通过":digest==null?"已保存 · 无参考摘要，待核实":"已保存 · 与手动参考摘要一致";
            foreach(var p in parts){try{File.Delete(p.FileName);}catch(IOException){}}
            try{if(File.Exists(originFile))File.Delete(originFile);}catch(IOException){}
        }
        try{Directory.Delete(cache,false);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
// External downloader relay helper: HTTPS only, blocks credentials, never auto-executes downloaded installers.
internal static class ExternalDownloader {
    internal sealed class Tool {
        internal string Id, Name, Path;
        internal bool CopyOnly;
    }
    internal static string SanitizeRelayUrl(string raw, out string reason, out bool hasQueryOrFragment) {
        reason = null;
        hasQueryOrFragment = false;
        if (String.IsNullOrWhiteSpace(raw) || raw.Length > 2048 || raw.Any(Char.IsControl) ||
            raw.Contains("\\") || raw.Contains("\"") || raw.Contains("`") || raw.Contains("$")) {
            reason = "下载链接格式不安全，无法传递给外部下载器。";
            return null;
        }
        Uri uri;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length > 0 || !uri.IsDefaultPort || uri.IsLoopback ||
            uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains(".") || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) {
            reason = "仅允许无凭据、标准 HTTPS 端口的公网下载链接。";
            return null;
        }
        hasQueryOrFragment = uri.Query.Length > 0 || uri.Fragment.Length > 0;
        if (hasQueryOrFragment) {
            reason = "此链接含查询参数或片段，可能含临时凭据，无法交给外部下载器。";
            return null;
        }
        return uri.AbsoluteUri;
    }
    internal static string BuildArgs(string toolId, string safeUrl) {
        string reason; bool hasQ;
        string checkedUrl = SanitizeRelayUrl(safeUrl, out reason, out hasQ);
        if (checkedUrl == null) return null;
        string quoted = "\"" + checkedUrl + "\"";
        switch ((toolId ?? "").ToLowerInvariant()) {
            case "idm":
                // /a adds to queue without auto-starting or executing anything.
                return "/a /d " + quoted;
            case "fdm":
            case "ndm":
            case "motrix":
                return quoted;
            case "aria2c":
                // Copy-only command string with strict certificate verification.
                return "aria2c --check-certificate=true --continue=true --max-connection-per-server=4 " + quoted;
            default:
                return null;
        }
    }
    static string FirstExisting(string[] paths) {
        foreach (string p in paths) {
            try { if (!String.IsNullOrEmpty(p) && Path.IsPathRooted(p) && File.Exists(p)) return p; }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
        return null;
    }
    internal static List<Tool> Detect() {
        var list = new List<Tool>();
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string idm = FirstExisting(new string[] {
            Path.Combine(pf86, @"Internet Download Manager\IDMan.exe"),
            Path.Combine(pf, @"Internet Download Manager\IDMan.exe")
        });
        if (idm != null) list.Add(new Tool { Id = "idm", Name = "IDM (Internet Download Manager)", Path = idm });
        string fdm = FirstExisting(new string[] {
            Path.Combine(pf, @"Softdeluxe\Free Download Manager\fdm.exe"),
            Path.Combine(pf86, @"Softdeluxe\Free Download Manager\fdm.exe"),
            Path.Combine(local, @"Programs\Softdeluxe\Free Download Manager\fdm.exe")
        });
        if (fdm != null) list.Add(new Tool { Id = "fdm", Name = "FDM (Free Download Manager)", Path = fdm });
        string ndm = FirstExisting(new string[] {
            Path.Combine(pf, @"Neat Download Manager\NeatDM.exe"),
            Path.Combine(pf86, @"Neat Download Manager\NeatDM.exe")
        });
        if (ndm != null) list.Add(new Tool { Id = "ndm", Name = "NDM (Neat Download Manager)", Path = ndm });
        string motrix = FirstExisting(new string[] {
            Path.Combine(local, @"Programs\Motrix\Motrix.exe"),
            Path.Combine(pf, @"Motrix\Motrix.exe")
        });
        if (motrix != null) list.Add(new Tool { Id = "motrix", Name = "Motrix", Path = motrix });
        list.Add(new Tool { Id = "aria2c", Name = "复制 aria2c 下载命令", CopyOnly = true });
        return list;
    }
    internal static bool Relay(System.Windows.Window owner, Tool tool, string rawUrl, string expectedSha256) {
        string reason; bool hasQ;
        string safeUrl = SanitizeRelayUrl(rawUrl, out reason, out hasQ);
        if (safeUrl == null) throw new InvalidOperationException(reason);
        string args = BuildArgs(tool.Id, safeUrl);
        if (args == null) throw new InvalidOperationException("无法为所选下载器生成安全参数。");
        string shaHint = VerificationPolicy.NormalizeSha256(expectedSha256) != null
            ? "\n\n下载完成后请在详情页的「外部下载器」菜单里选回文件，核对 SHA-256：\n" + expectedSha256.ToLowerInvariant()
            : "\n\n下载完成后请自行核对官方 SHA-256 与数字签名。";
        bool clipboard=tool.Id=="fdm"||tool.Id=="ndm"||tool.Id=="motrix";
        string queryHint=clipboard?"\n将复制链接并打开下载器，请在下载器内粘贴。":"";
        if (tool.CopyOnly) {
            string msg = "即将复制 aria2c 下载命令到剪贴板（不自动执行、不传凭据）：\n\n" + new Uri(safeUrl).IdnHost + queryHint + shaHint;
            if (System.Windows.MessageBox.Show(owner, msg, "寻包 · 外部下载器",
                System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.Cancel) != System.Windows.MessageBoxResult.OK) return false;
            string hash=VerificationPolicy.NormalizeSha256(expectedSha256);
            if(hash!=null)args=args.Replace("aria2c ","aria2c --checksum=sha-256="+hash+" ");
            System.Windows.Clipboard.SetText(args);
            return true;
        }
        string confirm = "将使用外部下载器「" + tool.Name + "」。\n" +
            "不会传递 Cookie/凭据，下载完成后寻包不会自动运行安装包。\n\n" +
            "目标主机：" + new Uri(safeUrl).IdnHost + "\n程序：" + tool.Path + queryHint + shaHint;
        if (System.Windows.MessageBox.Show(owner, confirm, "寻包 · 外部下载器",
            System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.Cancel) != System.Windows.MessageBoxResult.OK) return false;
        if(clipboard){System.Windows.Clipboard.SetText(safeUrl);args="";}
        Process.Start(new ProcessStartInfo(tool.Path, args) { UseShellExecute = false });
        return true;
    }
}
}
