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
    static void Recovery(string dir,byte[] bytes){
        var token=CancellationToken.None;
        var e=new Entry{Target="Recovery",Version="1",Url="https://example.invalid/test.msi",Hash=Hash(bytes),OfflineAllowed=true};
        var fallback=new Transfer(e,dir){RetryDelay=1};
        int full=0;
        fallback.Source=(a,b,c)=>{
            if(a<0)Interlocked.Increment(ref full);
            return Memory(bytes,a,b,b==0);
        };
        fallback.Run(token);
        Check(full==1&&fallback.Whole&&fallback.Received==bytes.Length,"range lost mid-transfer, single clean restart");
        e.Version="2";
        var fail=new Transfer(e,dir){RetryDelay=1};
        int attempts=0;
        fail.Source=(a,b,c)=>{
            if(a==0&&b>0){Interlocked.Increment(ref attempts);throw new TimeoutException("injected");}
            return Memory(bytes,a,b);
        };
        try{fail.Run(token);throw new Exception("persistent timeout ignored");}catch(IOException){}
        Check(attempts==5&&fail.Received==bytes.Length-Transfer.Step(bytes.Length)&&!File.Exists(fail.Destination),"bounded retries, healthy parts preserved");
        var resume=new Transfer(e,dir){Adaptive=false};
        resume.Source=(a,b,c)=>{
            if(b>0&&(resume.Connections!=1||a>0))throw new Exception("unexpected request");
            return Memory(bytes,a,b);
        };
        resume.Run(token);
        Check(resume.NetworkBytes==Transfer.Step(bytes.Length),"manual single connection requests only missing bytes");
        var now=new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero);
        Check(Transfer.RetryAfter("4",now)==4000&&Transfer.RetryAfter(now.AddSeconds(20).ToString("r"),now)==20000&&
            Transfer.RetryAfter("invalid",now)==0&&Transfer.RetryAfter("9999",now)>120000,"Retry-After seconds, date and limits");
        e.Version="3";
        var busy=new Transfer(e,dir){RetryDelay=1};
        using(var cancel=new CancellationTokenSource()){
            busy.Source=(a,b,c)=>{cancel.CancelAfter(100);throw new Transfer.Busy(10000,"HTTP 429");};
            var watch=System.Diagnostics.Stopwatch.StartNew();
            try{busy.Run(cancel.Token);throw new Exception("cancel ignored");}catch(OperationCanceledException){}
            Check(busy.Retries==1&&busy.CooldownSeconds>0&&watch.ElapsedMilliseconds<2000,"cancel during 429 cooldown");
        }
        e.Version="4";
        var changed=new Transfer(e,dir);
        changed.Source=(a,b,c)=>{var r=Memory(bytes,a,b);if(b>0)r.Size++;return r;};
        try{changed.Run(token);throw new Exception("size change ignored");}catch(InvalidDataException){}
        Check(!File.Exists(changed.Destination)&&changed.Retries==0,"changed total stops before publication");
        e.Version="5";
        var throttle=new Transfer(e,dir){RetryDelay=1};
        int hits=0;
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        throttle.Source=(a,b,c)=>{
            if(Interlocked.Increment(ref hits)==1)throw new Transfer.Busy(100,"HTTP 429");
            if(elapsed.ElapsedMilliseconds<95)throw new Exception("premature retry");
            return Memory(bytes,a,b);
        };
        throttle.Run(token);
        Check(throttle.Retries==1&&File.Exists(throttle.Destination),"resume after server cooldown");
        var small=bytes.Take(262144).ToArray();e.Hash=Hash(small);
        var times=new System.Collections.Generic.List<long>();
        for(int i=0;i<30;i++){
            e.Version="weak-"+i;
            var t=new Transfer(e,dir){RetryDelay=2};
            int interruptions=1+i%4;
            t.Source=(a,b,c)=>{
                if(b>0&&interruptions-->0)return Memory(small,a,a+1234+i);
                if(b>0&&i%4>0&&(t.Connections!=1||t.Phase!="单连接补下载"))throw new Exception("not in repair");
                return Memory(small,a,b);
            };
            elapsed.Restart();t.Run(token);times.Add(elapsed.ElapsedMilliseconds);
            if(t.NetworkBytes!=small.Length||t.Retries!=1+i%4||!File.Exists(t.Destination))throw new Exception("recovery "+i);
        }
        times.Sort();
        Check(times.Count==30,"30/30 recoveries, zero duplicate payload bytes, median "+times[15]+"ms p95 "+times[28]+"ms (simulated)");
        string upper=new string('A',64);
        Check(PackageInspector.ReportUrl(upper)=="https://www.virustotal.com/gui/file/"+upper.ToLowerInvariant()&&
            new[]{null,"",upper+"\n",upper+" ",upper.Substring(1),new string('G',64)}.All(x=>PackageInspector.ReportUrl(x)==null),"strict VirusTotal URL");
        e.Target="Git.Git";e.Version="2.45.1";
        Check(Engine.InstallCommand(e).Contains("--version")&&Engine.InstallCommand(e).Contains("--exact --source winget"),"version pinned WinGet command");
        e.Version="2&calc";Check(Engine.InstallCommand(e)==null,"reject command metacharacters");
        P1P2(dir);
    }
    static void P1P2(string dir){
        var token=CancellationToken.None;
        // 1. Concurrency normalization & 4/8/16 actual segment parallelism
        Check(Transfer.DefaultMaxConnections==4,"default concurrency is 4");
        Check(Transfer.NormalizeMaxConnections(1)==4&&Transfer.NormalizeMaxConnections(4)==4&&
            Transfer.NormalizeMaxConnections(6)==8&&Transfer.NormalizeMaxConnections(8)==8&&
            Transfer.NormalizeMaxConnections(12)==16&&Transfer.NormalizeMaxConnections(32)==16,"normalize concurrency to 4/8/16");
        var big=new byte[36*1024*1024];new Random(11).NextBytes(big);
        string bigHash=Hash(big);
        foreach(int level in new[]{4,8,16}){
            var entry=new Entry{Target="Concurrency.Test",Version="c-"+level,Url="https://example.invalid/big.msi",Hash=bigHash,OfflineAllowed=true};
            var job=new Transfer(entry,dir){Adaptive=true,MaxConnections=level,RetryDelay=1};
            Check(job.IsExperimentalConcurrency==(level==16),"experimental flag for "+level);
            job.Source=(a,b,c)=>Memory(big,a,b);
            job.Run(token);
            Check(job.PeakConnections==level&&File.Exists(job.Destination),"peak connections reached "+level);
        }

        // 2. Trusted mirrors (require upstream SHA-256) & Microsoft Store guard
        string sampleHash=new string('a',64);
        Check(Sources.ResolveMirror("https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi","")==null,"mirror requires upstream sha256");
        Check(Sources.ResolveMirror("https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi","bad-hash")==null,"mirror rejects invalid sha256");
        var nodeM=Sources.ResolveMirror("https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi",sampleHash);
        Check(nodeM!=null&&nodeM.Url=="https://mirrors.cloud.tencent.com/nodejs-release/v22.12.0/node-v22.12.0-x64.msi","Node.js Tencent mirror mapping");
        var goM=Sources.ResolveMirror("https://go.dev/dl/go1.23.4.windows-amd64.msi",sampleHash);
        Check(goM!=null&&goM.Url=="https://mirrors.aliyun.com/golang/go1.23.4.windows-amd64.msi","Go Aliyun mirror mapping");
        var gitM=Sources.ResolveMirror("https://github.com/git-for-windows/git/releases/download/v2.47.1.windows.1/Git-2.47.1-64-bit.exe",sampleHash);
        Check(gitM!=null&&gitM.Url=="https://repo.huaweicloud.com/git-for-windows/v2.47.1.windows.1/Git-2.47.1-64-bit.exe","Git Huawei mirror mapping");
        var pyM=Sources.ResolveMirror("https://www.python.org/ftp/python/3.12.8/python-3.12.8-amd64.exe",sampleHash);
        Check(pyM!=null&&pyM.Url=="https://repo.huaweicloud.com/python/3.12.8/python-3.12.8-amd64.exe","Python Huawei mirror mapping");
        var jdkM=Sources.ResolveMirror("https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.5%2B11/OpenJDK21U-jdk_x64_windows_hotspot_21.0.5_11.msi",sampleHash);
        Check(jdkM!=null&&jdkM.Url=="https://mirrors.tuna.tsinghua.edu.cn/Adoptium/21/jdk/x64/windows/OpenJDK21U-jdk_x64_windows_hotspot_21.0.5_11.msi"&&jdkM.Note.Contains("待实测"),"Temurin TUNA mirror candidate flagged unverified");
        Check(Sources.ResolveMirror("https://nodejs.org/dist/v22.12.0/..%2f..%2fbad.msi",sampleHash)==null&&
            Sources.ResolveMirror("https://github.com/git-for-windows/git/releases/download/v2.47.0-rc1/Git-2.47.0-rc1-64-bit.exe",sampleHash)==null,"mirror rejects traversal and pre-release tags");
        Check(Sources.ResolveMirror("https://desktop.docker.com/win/main/amd64/Docker%20Desktop%20Installer.exe",sampleHash)==null,"Docker Desktop has no mirror mapping");
        Check(Sources.DirectoryPages(new Intent("Packet Tracer Pro")).Count==0,"no Store link for unknown query");
        Check(Sources.DirectoryPages(new Intent("Node.js")).Any(x=>x.Channel=="Microsoft Store"&&x.StoreUrl!=null&&x.StoreUrl.StartsWith("https://apps.microsoft.com/search?query=")),"known Windows app includes Microsoft Store link");

        // Mirror download MUST verify upstream SHA-256 and reject tampered bytes
        var mBytes=new byte[2*1024*1024+17];new Random(19).NextBytes(mBytes);
        var mEntry=new Entry{
            Target="OpenJS.NodeJS.LTS",Version="22.12.0",
            Url="https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi",
            Hash=Hash(mBytes),OfflineAllowed=true,UseMirror=true
        };
        Sources.AttachMirror(mEntry);
        Check(mEntry.MirrorUrl=="https://mirrors.cloud.tencent.com/nodejs-release/v22.12.0/node-v22.12.0-x64.msi","AttachMirror attaches verified mapping");
        string original=mEntry.MirrorUrl;
        mEntry.MirrorUrl="https://other.example.org/app.msi";
        Check(!Transfer.EligibleMirror(mEntry),"reject unlisted mirror replacement");
        mEntry.MirrorUrl=original;
        Check(!jdkM.Enabled,"disable unverified mirror");
        Check(Sources.ResolveMirror("https://nodejs.org/dist/v22.12.0/node-v22.13.0-x64.msi",sampleHash)==null,"reject mixed versions");
        var mOk=new Transfer(mEntry,dir){RetryDelay=1};
        Check(mOk.UseMirror&&mOk.ActiveHost=="mirrors.cloud.tencent.com","mirror selected explicitly");
        mOk.Source=(a,b,c)=>Memory(mBytes,a,b);
        mOk.Run(token);
        Check(File.Exists(mOk.Destination),"mirror download verified against upstream SHA256");

        var tampered=(byte[])mBytes.Clone();tampered[100]^=0xFF;
        mEntry.Version="22.12.0-bad";
        var mBad=new Transfer(mEntry,dir){RetryDelay=1};
        mBad.Source=(a,b,c)=>Memory(tampered,a,b);
        try{mBad.Run(token);throw new Exception("tampered mirror accepted");}catch(InvalidDataException){}
        Check(!File.Exists(mBad.Destination),"tampered mirror discarded");

        // Official-first default even when mirror is attached
        mEntry.UseMirror=false;mEntry.Version="22.12.0-def";
        var mDefault=new Transfer(mEntry,dir);
        Check(!mDefault.UseMirror&&mDefault.ActiveHost=="nodejs.org","official source is default");

        // Switching origin mid-download clears stale .part files so origins are never mixed
        mEntry.UseMirror=false;mEntry.Version="22.12.0-swap";
        var swapOff=new Transfer(mEntry,dir){RetryDelay=1};
        var swapCancel=new CancellationTokenSource();
        swapOff.Source=(a,b,c)=>{
            if(a>0){while(swapOff.Received==0&&!c.IsCancellationRequested)Thread.Sleep(5);swapCancel.Cancel();c.ThrowIfCancellationRequested();}
            return Memory(mBytes,a,b);
        };
        try{swapOff.Run(swapCancel.Token);throw new Exception("swap pause ignored");}catch(OperationCanceledException){}
        mEntry.UseMirror=true;
        var swapMirror=new Transfer(mEntry,dir){RetryDelay=1};
        swapMirror.Source=(a,b,c)=>Memory(mBytes,a,b);
        swapMirror.Run(token);
        Check(swapMirror.Resumed==0&&swapMirror.NetworkBytes==mBytes.Length&&File.Exists(swapMirror.Destination),"origin switch clears stale partial segments");

        // 3. External downloader relay: block credentials, http, loopback, quotes, shell expansion, no auto-run
        string why;bool hasQ;
        Check(ExternalDownloader.SanitizeRelayUrl("http://example.org/a.exe",out why,out hasQ)==null,"block http relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://user:pass@example.org/a.exe",out why,out hasQ)==null,"block userinfo relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://127.0.0.1/a.exe",out why,out hasQ)==null,"block loopback relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://cdn.example.org/a.exe?token=secret",out why,out hasQ)==null,"block token query relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://cdn.example.org/a.exe?X-Amz-Signature=abcd",out why,out hasQ)==null,"block presigned query relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://cdn.example.org/a.exe?x-goog-signature=abcd",out why,out hasQ)==null,"block GCS presigned query relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://cdn.example.org/a.exe?cookie=abc",out why,out hasQ)==null,"block cookie query relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://cdn.example.org/a.exe\" --exec=calc",out why,out hasQ)==null,"block quote injection relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://cdn.example.org/a$(calc).exe",out why,out hasQ)==null,"block dollar expansion relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://cdn.example.org/a`id`.exe",out why,out hasQ)==null,"block backtick expansion relay");
        Check(ExternalDownloader.SanitizeRelayUrl("https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.5%2B11/app.msi",out why,out hasQ)!=null,"allow percent-encoded release URL");
        Check(ExternalDownloader.SanitizeRelayUrl("https://cdn.example.org/app.exe#token=value",out why,out hasQ)==null,"no fragments in external relay");
        string safeRelay="https://cdn.example.org/app-1.0.exe";
        Check(ExternalDownloader.BuildArgs("idm",safeRelay)=="/a /d \""+safeRelay+"\"","IDM queues without auto-start");
        string aria=ExternalDownloader.BuildArgs("aria2c",safeRelay);
        Check(aria!=null&&aria.Contains("--check-certificate=true")&&aria.Contains("--continue=true")&&!aria.Contains("cookie"),"aria2c copy command safe");

        // 4. Structured WinVerifyTrust mapping & Risk policy (10 boundary cases)
        var sigValid=VerificationPolicy.MapWinVerifyTrust("Windows",0,false);
        Check(sigValid.Status==SignatureStatus.Valid&&!sigValid.RevocationChecked&&sigValid.DisplayText.Contains("未联网检查吊销状态"),"WinVerifyTrust valid + offline revocation hint");
        var sigUnsigned=VerificationPolicy.MapWinVerifyTrust("Windows",unchecked((int)0x800B0100),false);
        Check(sigUnsigned.Status==SignatureStatus.Unsigned,"WinVerifyTrust unsigned");
        var sigBad=VerificationPolicy.MapWinVerifyTrust("Windows",unchecked((int)0x80096010),false);
        Check(sigBad.Status==SignatureStatus.Invalid&&!sigBad.DisplayText.Contains("通过"),"WinVerifyTrust bad digest invalid and safe text");
        var sigRevoked=VerificationPolicy.MapWinVerifyTrust("Windows",unchecked((int)0x800B010C),false);
        Check(sigRevoked.Status==SignatureStatus.Invalid,"WinVerifyTrust revoked invalid");
        var sigChain=VerificationPolicy.MapWinVerifyTrust("Windows",unchecked((int)0x800B010A),false);
        Check(sigChain.Status==SignatureStatus.Unknown,"WinVerifyTrust chaining unknown");
        var sigUnsupported=VerificationPolicy.MapWinVerifyTrust("Windows",unchecked((int)0x800B0003),false);
        Check(sigUnsupported.Status==SignatureStatus.Unsupported,"WinVerifyTrust subject form unknown unsupported");
        Check(VerificationPolicy.MapWinVerifyTrust("Android",0,false).Status==SignatureStatus.Unsupported,"non-Windows unsupported");

        string h1=new string('1',64),h2=new string('2',64);
        // Case 1: Valid signature CANNOT override hash mismatch
        var r1=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="setup.exe",Bytes=20*1024*1024,Platform="Windows",SourceType="在线",Channel="官网",
            IsTrustedSource=true,ComputedSha256=h1,ExpectedSha256=h2,Signature=sigValid
        });
        Check(r1.Level==RiskLevel.Blocked&&r1.HashConflict&&!r1.AllowPrimaryAction&&r1.Codes.Contains(RiskCode.HashMismatch),"hash mismatch blocks despite valid signature");

        var mismatch=VerificationPolicy.EvaluateRisk(new RiskInput{Signature=sigValid,ExpectedPublisher="Known vendor",PublisherMatched=false});
        Check(mismatch.Level==RiskLevel.Blocked&&!mismatch.AllowPrimaryAction,"expected publisher mismatch");
        var untrusted=VerificationPolicy.EvaluateRisk(new RiskInput{Signature=sigValid,FileName="setup.exe",Bytes=100000,ExpectedSha256=h1,ComputedSha256=h1,SourceType="本地"});
        Check(!untrusted.Codes.Contains(RiskCode.OfficialBootstrapper),"user supplied digest does not prove official origin");
        // Case 2: Official small bootstrapper
        var r2=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="ChromeSetup.exe",OriginalFilename="stub.exe",Bytes=800*1024,Platform="Windows",SourceType="在线",Channel="官网",
            IsTrustedSource=true,ComputedSha256=h1,ExpectedSha256=h1,Signature=sigValid
        });
        Check(r2.Level==RiskLevel.Info&&r2.AllowPrimaryAction&&r2.Codes.Contains(RiskCode.OfficialBootstrapper)&&r2.Codes.Contains(RiskCode.RevocationNotChecked),"official small bootstrapper");

        // Case 3: Suspicious small wrapper
        var r3=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="7z高速下载器.exe",Bytes=420*1024,Platform="Windows",SourceType="本地",Channel="本机文件",
            IsTrustedSource=false,ComputedSha256=h1,ExpectedSha256=null,Signature=sigValid
        });
        Check(r3.Level==RiskLevel.High&&!r3.AllowPrimaryAction&&r3.Codes.Contains(RiskCode.SuspiciousSmallWrapper),"suspicious small wrapper flagged");

        // Case 4: Valid offline without expected hash
        var r4=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="app.exe",Bytes=60*1024*1024,Platform="Windows",SourceType="在线",Channel="官网",
            IsTrustedSource=true,ComputedSha256=h1,Signature=sigValid
        });
        Check(r4.Level==RiskLevel.Info&&r4.AllowPrimaryAction&&r4.Codes.Contains(RiskCode.RevocationNotChecked),"valid offline revocation hint");

        // Case 5: Unsigned local unknown source
        var r5=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="tool.exe",Bytes=12*1024*1024,Platform="Windows",SourceType="本地",Channel="本机文件",
            IsTrustedSource=false,ComputedSha256=h1,Signature=sigUnsigned
        });
        Check(r5.Level==RiskLevel.Warning&&r5.Codes.Contains(RiskCode.UnsignedPackage)&&r5.Codes.Contains(RiskCode.UnknownSource),"unsigned local unknown source");

        // Case 6: Invalid signature
        var r6=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="tool.exe",Bytes=12*1024*1024,Platform="Windows",SourceType="在线",Channel="官网",
            IsTrustedSource=true,ComputedSha256=h1,Signature=sigBad
        });
        Check(r6.Level==RiskLevel.High&&!r6.AllowPrimaryAction&&r6.Codes.Contains(RiskCode.SignatureInvalid),"invalid signature blocked");

        // Case 7: Unknown signature (offline chaining)
        var r7=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="tool.exe",Bytes=12*1024*1024,Platform="Windows",SourceType="在线",Channel="官网",
            IsTrustedSource=true,ComputedSha256=h1,Signature=sigChain
        });
        Check(r7.Level==RiskLevel.Warning&&r7.Codes.Contains(RiskCode.SignatureUnknown),"unknown chaining warns without mislabeling");

        // Case 8: Unsupported format (APK)
        var r8=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="app.apk",Bytes=12*1024*1024,Platform="Android",SourceType="在线",Channel="F-Droid",
            IsTrustedSource=true,ComputedSha256=h1,Signature=VerificationPolicy.MapWinVerifyTrust("Android",0,false)
        });
        Check(r8.Level==RiskLevel.Info&&r8.Codes.Contains(RiskCode.SignatureUnsupported),"unsupported APK format");

        // Case 9: High-risk channel (网盘分享)
        var r9=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="app.exe",Bytes=30*1024*1024,Platform="Windows",SourceType="在线",Channel="网盘分享",
            IsRiskySource=true,ComputedSha256=h1,Signature=sigUnsigned
        });
        Check(r9.Level==RiskLevel.High&&!r9.AllowPrimaryAction&&r9.Codes.Contains(RiskCode.HighRiskChannel),"high risk channel blocked");

        // Case 10: VirusTotal URL normalization & rejection
        string upperTrim="  "+new string('B',64)+" ";
        Check(VerificationPolicy.BuildVirusTotalReportUrl(upperTrim)==null&&
            VerificationPolicy.BuildVirusTotalReportUrl("")==null&&
            VerificationPolicy.BuildVirusTotalReportUrl(new string('b',63))==null&&
            VerificationPolicy.BuildVirusTotalReportUrl(new string('z',64))==null,"VirusTotal pure URL policy");

        // Case 11: Small portable utility without wrapper/setup keyword is NOT falsely flagged as downloader wrapper
        var r11=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName="PackFinder.exe",Bytes=350*1024,Platform="Windows",SourceType="本地",Channel="本机文件",
            IsTrustedSource=false,ComputedSha256=h1,Signature=sigUnsigned
        });
        Check(r11.Level==RiskLevel.Warning&&!r11.Codes.Contains(RiskCode.SuspiciousSmallWrapper)&&r11.Codes.Contains(RiskCode.UnsignedPackage),"small portable exe avoids false wrapper flag");

        // Case 12: Certificate CN parsing, strict publisher matching, and upstream checksum URLs
        Check(VerificationPolicy.ParseCertificateCn("CN=\"Google LLC\", O=Google LLC, L=Mountain View, S=CA, C=US")=="Google LLC","parse quoted certificate CN");
        Check(VerificationPolicy.ParseCertificateCn("O=Mozilla Corporation, C=US")=="Mozilla Corporation","fallback certificate O when CN missing");
        Check(VerificationPolicy.MatchesPublisher("CN=Google LLC, O=Google LLC, C=US","Google LLC"),"exact normalized publisher match");
        Check(!VerificationPolicy.MatchesPublisher("CN=Fake Google Downloader Ltd, C=CN","Google LLC"),"reject spoofed substring publisher");
        Check(!VerificationPolicy.MatchesPublisher("CN=Google LLC, C=US",""),"blank expected publisher never matches");
        Check(Sources.UpstreamChecksumUrl("https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi")=="https://nodejs.org/dist/v22.12.0/SHASUMS256.txt","Node.js upstream checksum URL");
        Check(Sources.UpstreamChecksumUrl("https://go.dev/dl/go1.23.4.windows-amd64.msi")=="https://go.dev/dl/?mode=json","Go upstream checksum URL");
        Check(Sources.UpstreamChecksumUrl("https://github.com/git-for-windows/git/releases/download/v2.47.1.windows.1/Git-2.47.1-64-bit.exe")=="https://github.com/git-for-windows/git/releases/tag/v2.47.1.windows.1","Git upstream checksum page");
        Check(Sources.UpstreamChecksumUrl("https://www.python.org/ftp/python/3.12.8/python-3.12.8-amd64.exe")=="https://www.python.org/downloads/release/python-3128/","Python upstream checksum page");
        Check(Sources.UpstreamChecksumUrl("https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.5%2B11/OpenJDK21U-jdk_x64_windows_hotspot_21.0.5_11.msi").EndsWith(".sha256.txt"),"Temurin upstream checksum URL");
        Check(Sources.UpstreamChecksumUrl("https://desktop.docker.com/win/main/amd64/Docker%20Desktop%20Installer.exe")=="https://docs.docker.com/desktop/release-notes/","Docker upstream release notes URL");
        Check(Sources.UpstreamChecksumUrl("http://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi")==null,"reject non-HTTPS upstream checksum URL");
    }
    // Opt-in real mirror check. Reference taken from nodejs.org/dist/v22.12.0/SHASUMS256.txt.
    internal static void NodeMirror(){
        var e=new Entry{Type="在线",Target="OpenJS.NodeJS",Version="22.12.0",OfflineAllowed=true,UseMirror=true,
            Url="https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi",
            Hash="5fa43604523be95f8e73c4c98337a5c2bf02450a6525ad25ec2926e464e6bcef"};
        Sources.AttachMirror(e);
        var t=new Transfer(e,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"node-live",Guid.NewGuid().ToString("N").Substring(0,6))){MaxConnections=8};
        Check(t.UseMirror&&t.ActiveHost=="mirrors.cloud.tencent.com","Node live mirror host");
        using(var timeout=new CancellationTokenSource(120000))t.Run(timeout.Token);
        Print(t);
        var file=PackageInspector.Identify(t.Destination);
        PackageInspector.Verify(file,CancellationToken.None);
        Check(file.Hash==e.Hash&&file.Bytes==30818304,"Node mirror matches official SHA256 and length");
        Console.WriteLine("Peak "+t.PeakConnections+" signature "+file.Signature+" "+file.SignatureInfo.SignerName);
    }
    internal static void Direct(bool live){
        DirectTests.Run();
        var uri=DirectLink.Parse("https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi");
        Check(!DirectLink.Public(System.Net.IPAddress.Parse("10.0.0.1"))&&!DirectLink.Public(System.Net.IPAddress.Parse("::1")),"reject private destinations");
        Check(DirectLink.FileName(uri,null)=="node-v22.12.0-x64.msi","path fallback");
        Check(DirectLink.FileName(new Uri("https://example.org/dl"),"attachment; filename=app.msi")=="app.msi","file from response");
        var root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"direct",Guid.NewGuid().ToString("N").Substring(0,7));
        var data=new byte[3000000];
        var d=new DirectLink{Original=uri,Final=uri,Name="sample.zip",Ranges=true,Size=data.Length};
        var t=new Transfer(d.Package(null),root);
        Check(t.ForcedSingle,"no validator forces single");
        t.Source=(a,b,c)=>{if(a>=0)throw new Exception("unexpected range");return Memory(data,0,0,false);};
        t.Run(CancellationToken.None);
        Check(t.Inspection.Hash==Hash(data).ToLowerInvariant()&&t.Phase.Contains("待核实"),"unverified never marked verified");
        var bad=new Transfer(d.Package(new string('0',64)),root+"-bad");
        bad.Source=(a,b,c)=>Memory(data,a,b);
        try{bad.Run(CancellationToken.None);throw new Exception("mismatch accepted");}catch(InvalidDataException){}
        Check(!File.Exists(bad.Destination),"direct mismatch blocked");
        var mismatch=d.Package(Hash(data).ToLowerInvariant());
        mismatch.ExpectedPublisher="Unrelated Publisher";
        var rejected=new Transfer(mismatch,root+"-publisher");
        rejected.Source=(a,b,c)=>Memory(data,a,b);
        for(int attempt=0;attempt<2;attempt++){
            try{rejected.Run(CancellationToken.None);throw new Exception("publisher accepted");}catch(InvalidDataException){}
            Check(rejected.NetworkBytes>=data.Length&&!File.Exists(rejected.Destination)&&Directory.GetFiles(root+"-publisher","*.part",SearchOption.AllDirectories).Length==0,"publisher failure discards cache before retry");
        }
        if(!live)return;
        using(var ct=new CancellationTokenSource(120000)){
            var p=DirectLink.Probe(uri,x=>false,ct.Token);
            var real=new Transfer(p.Package("5fa43604523be95f8e73c4c98337a5c2bf02450a6525ad25ec2926e464e6bcef"),root);
            real.Run(ct.Token);Print(real);
            Check(real.Received==30818304&&real.PeakConnections>1,"official direct ranged download");
            Console.WriteLine(real.Inspection.Signature);
        }
    }
    public static void Run(bool remote){
        var token=CancellationToken.None;
        string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"transfer-tests",Guid.NewGuid().ToString("N").Substring(0,9));
        var bytes=new byte[6*1024*1024+131];new Random(7).NextBytes(bytes);
        var e=new Entry{Target="Test.Example",Version="1.0",Url="https://example.invalid/test.msi",Hash=Hash(bytes),OfflineAllowed=true};
        var t=new Transfer(e,dir){RetryDelay=2};int fail=1;
        t.Source=(a,b,c)=>{
            if(b-a>8000&&Interlocked.Exchange(ref fail,0)==1)return Memory(bytes,a,a+8000);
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
        Recovery(dir,bytes);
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
