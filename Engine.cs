using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
[assembly: System.Reflection.AssemblyProduct("PackFinder")]
[assembly: System.Reflection.AssemblyTitle("寻包 · PackFinder")]
[assembly: System.Reflection.AssemblyFileVersion("2.0.3.0")]

namespace PackFinder {
public class Entry {
    internal DirectLink Direct;
    public string Source,Platform,Product,Package,Page,Extra,Signature,Stamp,SizeText;
    public string MirrorUrl,MirrorSource,MirrorNote,StoreUrl,ExpectedHash,ExpectedPublisher;
    public SignatureVerdict SignatureInfo;
    public RiskVerdict RiskInfo;
    public bool Risk,Preview,FolderOnly,ByName,External,UseMirror;
    public AppGroup Group;
    public string Channel {get{return Source??(Type=="本地"?"本机文件":Type=="已装"?"已安装":"WinGet");}}
    public string SystemName {get{return Platform??(Type=="本地"?PackageInspector.Platform(Target):"Windows");}}
    public bool IsWinget {get{return Type=="在线" && Source==null;}}
    public string Type, Name, Version, Key, Target, Vendor, Url, Site, Hash, NewVersion, Launch, Note;
    public int Rank;
    public long Bytes;
    public bool Loaded, Guess, Portable, OfflineAllowed;
    public string ProgramFile;
    public string Title {get {return Name;}}
    public string Info {get {return Target;}}
    public string Ver {get {return String.IsNullOrEmpty(Version) ? "" : Version;}}
    public string Icon {get {return Group!=null?"\uE71D":Risk?"\uE7BA":Type=="本地" ? "\uE838" : Type=="已装" ? "\uECAA" : "\uE753";}}
    public string Hue {get {return Risk?"#A25613":Type=="本地" ? "#996010" : Type=="已装" ? "#007866" : "#295CD0";}}
    public string Tint {get {return Risk?"#FFF0DE":Type=="本地" ? "#FFF1D4" : Type=="已装" ? "#DDF6EE" : "#E6EFFF";}}
    public string Kind {get {return Group!=null?Platform:Risk?"待核实":Type=="本地" ? (Portable?"便携程序":Guess?"待核对":"安装包") : Type=="已装" ? "已安装" : Source??(Rank>=4?"相关包":"WinGet");}}
}
public class Query {
    // First field is the WinGet query. Other fields are local names and search aliases.
    const string Groups=@"PackFinder|寻包
CC Switch|CC-Switch|CCSwitch
Tencent|腾讯
WeChat|微信|Weixin|微信电脑版|微信PC版|腾讯微信|WeChatSetup|WeChatWin
WeCom|企业微信|WXWork
QQ|腾讯QQ|QQNT
DingTalk|钉钉
Feishu|飞书
TencentMeeting|腾讯会议|WeMeet
BaiduNetdisk|百度网盘|百度云盘|百度云
AliyunDrive|阿里云盘|aDrive
Quark|夸克|夸克网盘
Bilibili|哔哩哔哩|B站
Douyin|抖音
NetEase.CloudMusic|网易云音乐|CloudMusic|NeteaseCloudMusic
QQMusic|QQ音乐
Thunder|迅雷|Xunlei
Weiyun|微云
WPS|金山办公|WPS Office
Chrome|谷歌浏览器|谷歌|Google Chrome|ChromeSetup
Microsoft.Edge|Edge|微软浏览器|Microsoft Edge|MicrosoftEdge
Firefox|火狐|火狐浏览器
Brave|Brave Browser
Visual Studio Code|vscode|vs code|VSCodeUserSetup|VSCodeSetup
7zip|7-Zip|7z
Bandizip|班迪压缩
PotPlayer|PotPlayer播放器
VLC|VideoLAN
OBS Studio|OBSStudio|OBS
Jianying|剪映|剪映专业版|JianyingPro
Snipaste|截图贴图
SumatraPDF|Sumatra PDF
Acrobat Reader|Adobe Reader|AcroRdr
Everything|文件搜索
Notepad++|npp
Python|Python编程
Node.js|nodejs
Git.Git|Git|Git for Windows
GitHub Desktop|GitHubDesktop
Docker Desktop|DockerDesktop
Steam|Steam客户端
Telegram|电报|Telegram Desktop|tsetup
Obsidian|黑曜石
Notion|Notion Setup
PowerToys|Microsoft PowerToys
Bitwarden|比特沃登
Zoom|Zoom Workplace
Spotify|Spotify音乐
Microsoft.Office|Microsoft 365|Office365
OneDrive|微软云盘
ToDesk|ToDesk远程控制
SunloginClient|向日葵|向日葵远程控制
QQBrowser|QQ浏览器
Lenovo.LegionZone|拯救者领域";
    public string Raw, Online;
    public string[] Terms;
    public Query(string input) {
        Raw=input.Trim().TrimEnd('\\','/');
        var group=Groups.Split('\n').Select(g=>g.Trim().Split('|')).FirstOrDefault(g=>g.Any(t=>Norm(t)==Norm(Raw)));
        Online=group==null?Raw:group[0];
        Terms=(group??new[]{Raw}).Concat(new[]{Raw}).Select(Norm).Where(x=>x.Length>0).Distinct().ToArray();
    }
    public static string Norm(string s) {return Regex.Replace((s??"").ToLowerInvariant(),@"[\s.\-_（）()]","");}
    public bool Match(string name) {var n=Norm(name);return Terms.Any(t=>n.Contains(t));}
    public int Score(string name) {var n=Norm(name);return Terms.Contains(n)?0:Terms.Any(t=>n.StartsWith(t))?1:Match(name)?2:4;}
}
public static class Engine {
    public static string Downloads {
        get{
            string p=null;
            try{p=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders","{374DE290-123F-4565-9164-39C4925E467B}",null) as string;}
            catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
            return String.IsNullOrEmpty(p)?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"):Environment.ExpandEnvironmentVariables(p);
        }
    }
    public static string Winget {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Microsoft\WindowsApps\winget.exe");}}
    public static string Quote(string s) {
        if(s.Any(c=>c=='"' || Char.IsControl(c)))throw new ArgumentException("请去掉双引号或控制字符");
        return "\""+s+new string('\\',s.Length-s.TrimEnd('\\').Length)+"\"";
    }
    public static string PackageArgs(string verb,Entry e) {
        if(!Regex.IsMatch(e.Target,@"^[\w][\w+.-]*$")) throw new Exception("软件包标识不完整，请按全名重搜。");
        return verb+" --id "+Quote(e.Target)+" --exact --source winget";
    }
    internal static string InstallCommand(Entry e){
        if(!Regex.IsMatch(e.Target??"", @"\A[A-Za-z0-9][A-Za-z0-9._+-]*\z")||
           !Regex.IsMatch(e.Version??"", @"\A[A-Za-z0-9][A-Za-z0-9._+-]*\z"))return null;
        return "winget "+PackageArgs("install",e)+" --version "+Quote(e.Version);
    }
    internal const int CommandTimeout=75;
    public static string Run(string args,CancellationToken ct,int seconds=CommandTimeout) {
        ct.ThrowIfCancellationRequested();
        var info=new ProcessStartInfo(Winget,args+" --disable-interactivity"){
            UseShellExecute=false, RedirectStandardOutput=true, RedirectStandardError=true,CreateNoWindow=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        using(var p=Process.Start(info)) {
            var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
            var watch=Stopwatch.StartNew();
            while(!p.WaitForExit(90)){
                if(ct.IsCancellationRequested||watch.Elapsed.TotalSeconds>seconds){
                    try{p.Kill();}catch{}
                    ct.ThrowIfCancellationRequested(); throw new Exception("WinGet 响应超时，请重试。");
                }
            }
            var output=Regex.Replace(stdout.Result+"\n"+stderr.Result,@"\x1B\[[0-9;?]*[a-zA-Z]","").Replace('\r','\n');
            if(p.ExitCode!=0){
                if((uint)p.ExitCode==0x8A150014 || Regex.IsMatch(output,@"找不到与输入条件匹配|未找到符合|No (installed )?package found",RegexOptions.IgnoreCase))return "";
                var msg=output.Split('\n').LastOrDefault(l=>l.Trim().Length>4);
                throw new Exception("WinGet 0x"+p.ExitCode.ToString("X8")+"  "+(msg??"请检查软件源"));
            }
            return output;
        }
    }
    public static List<Entry> Packages(Query q,bool installed,CancellationToken ct) {
        var rows=new List<Entry>();
        string arg=(installed?"list":"search")+" --query "+Quote(q.Online)+" --source winget --count 60";
        string output=Run(arg,ct);
        bool table=false;
        foreach(string line in output.Split('\n')) {
            if(line.Trim().StartsWith("------")){table=true;continue;}
            if(!table)continue;
            var m=Regex.Match(line.Trim(),@"^(.+?)\s+((?=[\w.+-]*[a-zA-Z])[\w][\w+-]*(?:\.[\w+-]+)+)\s+((?:[<>]\s+)?\S+)(?:\s+(.+))?$");
            if(!m.Success)continue;
            var name=m.Groups[1].Value.Trim();var id=m.Groups[2].Value;
            string v=m.Groups[3].Value;
            if(v.Contains("…"))continue;
            int rank=Math.Min(q.Score(name),q.Score(id));
            if(installed && rank>2)continue;
            rows.Add(new Entry{Type=installed?"已装":"在线",Name=name,Target=id,Key=(installed?"i:":"p:")+id+"|"+v,
                Version=v,NewVersion=installed?m.Groups[4].Value.Trim():"",Rank=rank});
        }
        if(!installed && output.Trim().Length>0 && rows.Count==0)throw new Exception("结果列可能被截断，请输入更完整的软件名。");
        return rows;
    }
    public static string Field(string s,string names){
        return Regex.Match(s,@"(?im)^[ \t]*(?:"+names+@")[ \t]*[:：][ \t]*([^\n]+)").Groups[1].Value.Trim();
    }
    public static string Web(string s) {
        Uri u;return Uri.TryCreate(s,UriKind.Absolute,out u)&&(u.Scheme=="https"||u.Scheme=="http")&&!String.IsNullOrEmpty(u.Host)&&u.UserInfo==""?u.AbsoluteUri:null;
    }
    public static void Details(Entry e,CancellationToken ct){
        var data=Run(PackageArgs("show",e)+" --version "+Quote(e.Version),ct);
        e.Site=Web(Field(data,"主页|首頁|Homepage|Home Page"))??Web(Field(data,"Publisher Url|发布服务器 URL|发布者 URL|發行者 URL"));
        e.Url=Web(Field(data,"Installer Url|安装程序 URL|安裝程式 URL"));
        e.Hash=Field(data,"Installer SHA256|安装程序 SHA256|安裝程式 SHA256");
        e.OfflineAllowed=Regex.IsMatch(Field(data,"Offline Distribution Supported|Supports Offline Distribution|支持脱机分发|支援離線散發"),"^(true|yes|是)$",RegexOptions.IgnoreCase)
            && !Regex.IsMatch(data,@"(?im)^\s*(?:Agreements|Package Agreements|协议|套件合約|程序包协议)\s*[:：]");
        e.Vendor=Field(data,"Publisher|发布者|發行者");
        Sources.AttachMirror(e);
        e.Loaded=true;
    }
    static string Value(RegistryKey k,string field){return Convert.ToString(k.GetValue(field));}
    static string CleanPath(string raw){
        if(String.IsNullOrWhiteSpace(raw))return null;
        string path=Environment.ExpandEnvironmentVariables(raw.Trim()).Trim();
        path=Regex.Replace(path,@",\s*-?\d+\s*$","").Trim().Trim('"').Replace('/',Path.DirectorySeparatorChar);
        if(!Regex.IsMatch(path,@"^[A-Za-z]:\\") || path.IndexOfAny(Path.GetInvalidPathChars())>=0)return null;
        try{return Path.GetFullPath(path);}catch{return null;}
    }
    static bool MainFile(string p){
        if(p==null || !p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(p))return false;
        var file=Path.GetFileName(p);
        return !Excluded.IsMatch(file)&&!Regex.IsMatch(file,@"(?i)^(setup|install|uninst|msiexec|rundll32|cmd|powershell|explorer|wscript|update|updater)([._-]|$)|(?:setup|installer|uninst|updater)\.exe$");
    }
    static string SpecificFolder(string path){
        if(path==null||!Directory.Exists(path))return null;
        string dir=path.TrimEnd('\\');
        if(dir.Length<=3||Regex.IsMatch(dir,@"(?i)\\(program files( \(x86\))?|windows|users|apps|programs|downloads|software|软件|应用|应用程序|安装包|桌面|desktop)$"))return null;
        return dir;
    }
    static string FromShortcut(Query names,CancellationToken ct){
        object shell=null;
        try{
            foreach(var root in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory,Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms}){
                var folder=Environment.GetFolderPath(root);
                if(String.IsNullOrEmpty(folder))continue;
                var dirs=new Queue<Tuple<string,int>>();
                dirs.Enqueue(Tuple.Create(folder,root==Environment.SpecialFolder.Programs||root==Environment.SpecialFolder.CommonPrograms?3:0));
                while(dirs.Count>0){
                    ct.ThrowIfCancellationRequested();
                    var item=dirs.Dequeue();
                    foreach(var file in Safe(item.Item1,true)){
                        if(!file.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||names.Score(Path.GetFileNameWithoutExtension(file))!=0)continue;
                        object link=null;
                        try{
                            if(shell==null)shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                            link=shell.GetType().InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{file});
                            var exe=CleanPath((string)link.GetType().InvokeMember("TargetPath",System.Reflection.BindingFlags.GetProperty,null,link,null));
                            if(MainFile(exe))return exe;
                        }catch{}finally{if(link!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(link);}
                    }
                    if(item.Item2>0)foreach(var sub in Safe(item.Item1,false)){
                        try{if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0)dirs.Enqueue(Tuple.Create(sub,item.Item2-1));}catch{}
                    }
                }
            }
        }finally{if(shell!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);}
        return null;
    }
    internal static string ResolveFile(string name,string displayIcon,string installDir,CancellationToken ct){
        string icon=CleanPath(displayIcon);
        if(MainFile(icon))return icon;
        var names=new Query(Regex.Replace(name,@"\s+(?:版本\s*)?\d+(?:\.\d+)+(?:\s+\(.*\))?$",""));
        string fromLink=FromShortcut(names,ct);
        if(fromLink!=null)return fromLink;
        var iconDir=icon!=null&&File.Exists(icon)?SpecificFolder(Path.GetDirectoryName(icon)):null;
        var dir=SpecificFolder(CleanPath(installDir));
        foreach(var parent in new[]{iconDir,dir,dir==null?null:Path.Combine(dir,"bin"),dir==null?null:Path.Combine(dir,"Application")}.Where(d=>d!=null).Distinct()){
            ct.ThrowIfCancellationRequested();
            var exact=Safe(parent,true).Where(p=>names.Score(Path.GetFileNameWithoutExtension(p))==0&&MainFile(p)).Take(2).ToList();
            if(exact.Count==1)return exact[0];
        }
        return null;
    }
    public static List<Entry> Installed(Query q,CancellationToken ct){
        var items=new List<Entry>();
        foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
            ct.ThrowIfCancellationRequested();
            try{
            using(var root=RegistryKey.OpenBaseKey(hive,view))
            using(var list=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")){
                if(list==null)continue;
                foreach(var key in list.GetSubKeyNames()){
                    ct.ThrowIfCancellationRequested();
                    try{
                        using(var reg=list.OpenSubKey(key)){
                            if(reg==null)continue;
                            string name=Value(reg,"DisplayName"),v=Value(reg,"DisplayVersion"),loc=Value(reg,"InstallLocation").Trim('"');
                            if(name==""||(q!=null&&!q.Match(name))||Value(reg,"SystemComponent")=="1")continue;
                            string icon=Value(reg,"DisplayIcon");
                            string exe=q==null?null:ResolveFile(name,icon,loc,ct);
                            loc=exe!=null?Path.GetDirectoryName(exe):SpecificFolder(CleanPath(loc));
                            bool launch=exe!=null && String.Equals(exe,CleanPath(icon),StringComparison.OrdinalIgnoreCase) && q.Match(Path.GetFileNameWithoutExtension(exe)) && !Setup.IsMatch(Path.GetFileName(exe));
                            items.Add(new Entry{Type="已装",Name=name,Version=v,Vendor=Value(reg,"Publisher"),Key="r:"+name+"|"+v,Target=loc??"Windows 应用列表",ProgramFile=exe,Launch=launch?exe:null,Rank=q==null?0:q.Score(name),Site=Web(Value(reg,"URLInfoAbout")),Extra=q==null?icon:null});
                        }
                    }catch(OperationCanceledException){throw;}catch(Exception){}
                }
            }
            }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
        }
        return items.GroupBy(x=>x.Key).Select(g=>g.OrderByDescending(x=>x.ProgramFile!=null).First()).ToList();
    }
    public static readonly Regex Setup=new Regex(@"setup|install|安装|bootstrap|offline|webstub|(?:^|[_. -])(?:win(?:dows)?|x64|x86|arm64|amd64)(?:[_. -]|\d|$)|\d+\.\d+",RegexOptions.IgnoreCase);
    static readonly Regex Excluded=new Regex(@"^unins|uninstall|卸载|^remove|crashpad|crashreport|elevat(or|ion)|update_service|^update\.exe|helper\.exe|^maintenancetool",RegexOptions.IgnoreCase);
    internal const string SearchExtensions="exe;msi;msix;msixbundle;appx;appxbundle;msu;zip;7z;rar;apk;apks;xapk;apkm;ipa";
    static readonly HashSet<string> Extensions=new HashSet<string>(SearchExtensions.Split(';').Select(x=>"."+x),StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> Ignore=new HashSet<string>(@"Windows|WindowsApps|System Volume Information|$Recycle.Bin|$WinREAgent|Recovery|ProgramData|AppData|node_modules|.git|.svn|WinSxS|InstallerCache|Microsoft VS Code|.nuget|.cache|.codex|.vscode".Split('|'),StringComparer.OrdinalIgnoreCase);
    static readonly string[] Common={"Downloads","Download","下载","安装包","软件下载","软件","软件安装包","软件备份","Tools","Software","Packages","Installers","BaiduNetdiskDownload","ThunderDownload","迅雷下载"};
    internal static string FolderMatch(string dir,Query q,string root){
        while(!String.IsNullOrEmpty(dir)){
            string component=Path.GetFileName(dir);
            if(String.IsNullOrEmpty(component)||SharedInbox.Contains(component))break;
            if(q.Match(component))return component;
            if(String.Equals(dir,root,StringComparison.OrdinalIgnoreCase)||
                String.Equals(dir,Profile,StringComparison.OrdinalIgnoreCase))break;
            dir=Path.GetDirectoryName(dir);
        }
        return null;
    }
    static readonly string Profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly HashSet<string> SharedInbox=new HashSet<string>(new[]{
        "WeChat Files","xwechat_files","Tencent Files","FileRecv","QQfile_recv","FileStorage",
        "WeChatDownload","QQ下载","微信下载","BaiduNetdiskDownload","ThunderDownload","迅雷下载"
    },StringComparer.OrdinalIgnoreCase);
    // Cache metadata only. Matching and directory evidence are always query-specific.
    sealed class Properties {
        internal long Size,Written;
        internal string Version="",Company="",Description="",Info="";
        internal string[] Fields=new string[0];
    }
    static readonly Dictionary<string,Properties> Cache=new Dictionary<string,Properties>(StringComparer.OrdinalIgnoreCase);
    static Properties ReadProperties(FileInfo file,string ext){
        Properties m;
        string path=file.FullName;
        long size=file.Length,stamp=file.LastWriteTimeUtc.Ticks;
        lock(Cache){
            if(Cache.TryGetValue(path,out m)&&m.Size==size&&m.Written==stamp)return m;
        }
        m=new Properties{Size=size,Written=stamp};
        if(ext==".exe"){
            try{
                var meta=FileVersionInfo.GetVersionInfo(path);
                m.Version=meta.ProductVersion??meta.FileVersion??"";
                m.Company=meta.CompanyName??"";
                m.Description=meta.FileDescription??"";
                m.Fields=new[]{meta.ProductName,m.Description,meta.OriginalFilename,meta.InternalName,m.Company};
                m.Info=String.Join(" · ",m.Fields.Take(2).Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct());
            }catch(IOException){return m;}catch(System.ComponentModel.Win32Exception){return m;}catch(ArgumentException){return m;}
        }else{
            var apk=ApkInfo.Read(path);
            if(apk==null)return m;
            m.Version=apk.Version;m.Info=apk.Title;m.Fields=apk.Fields;
        }
        lock(Cache){
            if(Cache.Count>=4096)Cache.Clear();
            Cache[path]=m;
        }
        return m;
    }
    public static Entry Local(string path, Query q,bool broad){
        return Local(path,q,broad,FolderMatch(Path.GetDirectoryName(path),q,null));
    }
    static Entry Local(string path, Query q,bool broad,string folder){
        string name=Path.GetFileName(path),ext=Path.GetExtension(name).ToLowerInvariant();
        if(!Extensions.Contains(ext)||Excluded.IsMatch(name))return null;
        bool inName=q.Match(name);
        bool archive=ext==".zip"||ext==".7z"||ext==".rar";
        bool installer=ext==".exe" && Setup.IsMatch(name);
        bool byFolder=folder!=null && (installer || ext!=".exe" && !archive);
        if(!inName && !byFolder && ext!=".apk" && !(ext==".exe" && (installer || !broad)))return null;
        try{
            var f=new FileInfo(path);
            if(!f.Exists||f.Length==0||(f.Attributes & (FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)return null;
            string ver="",company="",desc="",info="",evidence=null,product=null,package=null;
            if(ext==".exe"||ext==".apk"){
                var meta=ReadProperties(f,ext);
                desc=meta.Description;company=meta.Company;ver=meta.Version;info=meta.Info;
                product=meta.Fields.FirstOrDefault();
                if(ext==".apk")package=meta.Fields.Skip(1).FirstOrDefault();
                if(Excluded.IsMatch(desc))return null;
                evidence=meta.Fields.FirstOrDefault(x=>!String.IsNullOrWhiteSpace(x)&&q.Match(x));
            }
            if(!inName && !byFolder && evidence==null)return null;
            bool fromName=false;
            if(String.IsNullOrWhiteSpace(ver)){
                var versionInName=Regex.Match(name,@"(?<!\d)(\d{1,5}(?:\.\d{1,6}){1,4})(?!\d)");
                if(versionInName.Success){ver=versionInName.Value;fromName=true;}
            }
            bool folderOnly=!inName && evidence==null;
            bool guess=archive || folderOnly || ext==".exe"&&!installer&&!Regex.IsMatch(desc,@"setup|install|安装",RegexOptions.IgnoreCase);
            if(guess && broad && ext==".exe" && !installer && Regex.IsMatch(path,@"(?i)\\(Program Files( \(x86\))?|Apps|Programs)\\") )return null;
            string why=inName?"文件名匹配":folderOnly?"上级目录匹配「"+folder+"」，请核对文件":"文件信息匹配「"+evidence+"」";
            if(info!="")why+=" · "+info;
            if(archive)why+=" · 压缩包内容未验证";
            else if(guess&&!folderOnly)why+=" · 可能是普通程序，请核对文件";
            if(fromName)why+=" · 版本来自文件名";
            return new Entry{Type="本地",Target=path,Name=name,Key="l:"+path,Version=ver,Vendor=company,Bytes=f.Length,
                Product=product,Package=package,FolderOnly=folderOnly,ByName=fromName,
                Rank=folderOnly?5:(guess?6:0)+(inName?Math.Min(q.Score(name),q.Score(Path.GetFileNameWithoutExtension(name))):2),Guess=guess,Note=why};
        }catch(Exception){return null;}
    }
    static IEnumerable<string> Safe(string dir,bool files){
        try{return files?Directory.GetFiles(dir):Directory.GetDirectories(dir);}catch{return new string[0];}
    }
    public static List<Entry> Scan(Query q,int mode,string custom,CancellationToken ct,Action<List<Entry>> emit,out string label){
        var found=new List<Entry>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        int dot=q.Raw.LastIndexOf('.');
        string fileQuery=dot>=0&&Extensions.Contains(q.Raw.Substring(dot))?q.Raw.Substring(dot):null;
        string boundary=mode==2&&!String.IsNullOrEmpty(custom)?Path.GetFullPath(custom).TrimEnd('\\','/'):null;
        string previousDir=null,match=null;
        var deferred=new List<string>();
        var timer=Stopwatch.StartNew();
        Action<Entry> publish=item=>{
            if(item==null||found.Count>=200)return;
            found.Add(item);
            if(found.Count==1||timer.ElapsedMilliseconds>=140||found.Count%20==0){
                emit(found.ToList());timer.Restart();
            }
        };
        Action flush=()=>{
            if(deferred.Count==0)return;
            if(found.Count>0)emit(found.ToList());
            // Read in parallel but only publish on the caller's thread.
            var candidates=deferred.AsParallel().WithDegreeOfParallelism(3).WithCancellation(ct)
                .WithMergeOptions(ParallelMergeOptions.NotBuffered).Select(path=>Local(path,q,mode==1,null));
            foreach(var item in candidates){
                publish(item);
                if(found.Count>=200)break;
            }
            deferred.Clear();
        };
        Action<string,bool> add=(p,broad)=>{
            if(fileQuery!=null&&(!p.EndsWith(fileQuery,StringComparison.OrdinalIgnoreCase)||!q.Match(Path.GetFileName(p))))return;
            string dir=Path.GetDirectoryName(p);
            if(dir!=previousDir){match=FolderMatch(dir,q,boundary);previousDir=dir;}
            if(!seen.Add(p))return;
            string ext=Path.GetExtension(p),file=Path.GetFileName(p);
            if(match==null&&!q.Match(file)){
                if(ext.Equals(".apk",StringComparison.OrdinalIgnoreCase)||
                    (ext.Equals(".exe",StringComparison.OrdinalIgnoreCase)&&(!broad||Setup.IsMatch(file)))){
                    deferred.Add(p);
                    if(mode==1&&deferred.Count>=192)flush();
                }
                return;
            }
            publish(Local(p,q,broad,match));
        };
        var dirs=new Queue<Tuple<string,int>>();
        Action<string,int> push=(d,n)=>{if(!String.IsNullOrEmpty(d)&&Directory.Exists(d))dirs.Enqueue(Tuple.Create(d,n));};
        string downloadRoot=null;
        if(mode==2)push(custom,100);
        else {
            string own=typeof(Engine).Assembly.Location;
            if(q.Match("PackFinder")||q.Match("寻包")||q.Match(Path.GetFileName(own))){
                var self=new FileInfo(own);
                if(self.Exists&&self.Extension.Equals(".exe",StringComparison.OrdinalIgnoreCase)){
                    seen.Add(own);
                    found.Add(new Entry{Type="本地",Product="PackFinder",Name=self.Name,Target=own,Key="l:"+own,Portable=true,Version=FileVersionInfo.GetVersionInfo(own).FileVersion,Bytes=self.Length,Note="寻包 · PackFinder 当前运行文件"});
                    emit(found.ToList());
                }
            }
            string dl=Downloads;
            if(dl==Path.GetPathRoot(dl))downloadRoot=dl;
            push(dl,downloadRoot!=null?1:12);
            push(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"),10);
            push(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),8);
            var docs=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if(!String.IsNullOrEmpty(docs)){
                foreach(var folder in new[]{"Downloads","安装包"})push(Path.Combine(docs,folder),12);
                // Search received files without walking chat databases, thumbnails or media caches.
                foreach(var app in new[]{"WeChat Files","xwechat_files","Tencent Files"}){
                    foreach(var account in Safe(Path.Combine(docs,app),false)){
                        ct.ThrowIfCancellationRequested();
                        try{if((File.GetAttributes(account)&FileAttributes.ReparsePoint)!=0)continue;}catch{continue;}
                        foreach(var sub in new[]{@"FileStorage\File",@"msg\file","FileRecv"})push(Path.Combine(account,sub),12);
                    }
                }
            }
            foreach(var disk in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed&&d.IsReady)){
                foreach(var name in Common)push(Path.Combine(disk.Name,name),12);
                if(mode==1)push(disk.Name,100);
            }
        }
        bool indexed=false;
        if(mode!=2){
            var matches=Index.Find(q,ct);
            indexed=matches!=null;
            if(indexed)foreach(var p in matches){ct.ThrowIfCancellationRequested();add(p,true);if(found.Count>=200)break;}
        }
        while(dirs.Count>0 && found.Count<200){
            ct.ThrowIfCancellationRequested();
            var it=dirs.Dequeue();var d=it.Item1;int depth=it.Item2,prev;
            if(visited.TryGetValue(d,out prev)&&prev>=depth)continue;
            visited[d]=depth;
            bool rootOrChild=downloadRoot!=null && (d==downloadRoot||Path.GetDirectoryName(d)==downloadRoot);
            FileSystemInfo[] children;
            try{children=new DirectoryInfo(d).GetFileSystemInfos();}
            catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}catch(System.Security.SecurityException){continue;}catch(ArgumentException){continue;}
            foreach(var sub in children){
                ct.ThrowIfCancellationRequested();
                if(sub is FileInfo){
                    if(Extensions.Contains(sub.Extension))add(sub.FullName,mode==1);
                    if(found.Count>=200)break;
                    continue;
                }
                if(depth<=0&&!rootOrChild)continue;
                string name=sub.Name;
                if(Ignore.Contains(name))continue;
                int next=depth-1;
                if(rootOrChild && (q.Match(name)||Common.Contains(name,StringComparer.OrdinalIgnoreCase)))next=Math.Max(next,12);
                if(next<0)continue;
                try{if((sub.Attributes&FileAttributes.ReparsePoint)==0)dirs.Enqueue(Tuple.Create(sub.FullName,next));}catch{}
            }
        }
        if(found.Count<200)flush();
        ct.ThrowIfCancellationRequested();
        label=(indexed?"Everything + ":"")+(mode==2?"指定目录":mode==1?"固定磁盘":"常用目录")+(found.Count>=200?" · 已达 200 条":"");
        return found;
    }
}
}
