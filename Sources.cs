using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PackFinder {
// Each provider runs independently. Only a catalogued project can offer direct
// downloads. Search-engine hits stay unverified, including GitHub links.
internal static class Sources {
    const string Github="https://github.com/";
    const int Limit=4194304;
    static readonly HttpClient client=Client();
    static HttpClient Client(){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        ServicePointManager.DefaultConnectionLimit=Math.Max(12,ServicePointManager.DefaultConnectionLimit);
        var c=new HttpClient(new HttpClientHandler{AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate,
            UseCookies=false,AllowAutoRedirect=false});
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PackFinder/2.0");
        c.Timeout=TimeSpan.FromSeconds(14);c.MaxResponseContentBufferSize=Limit;
        return c;
    }
    internal static string Get(string url,CancellationToken ct){
        using(var msg=client.GetAsync(url,ct).GetAwaiter().GetResult()){
            if((int)msg.StatusCode==429||(int)msg.StatusCode==403)throw new IOException("请求受限");
            msg.EnsureSuccessStatusCode();
            return Encoding.UTF8.GetString(msg.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult());
        }
    }
    static object Json(string s){return new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=32}.DeserializeObject(s);}
    static string Field(Map m,string name){
        object v;
        return m!=null&&m.TryGetValue(name,out v)?Clean(Convert.ToString(v)):"";
    }
    static IEnumerable<Map> Many(object obj){
        var a=obj as IEnumerable;
        return a==null?Enumerable.Empty<Map>():a.OfType<Map>();
    }
    static string Clean(string s){return Regex.Replace(s??"",@"[\x00-\x1f\u202a-\u202e\u2066-\u2069]"," ").Trim();}
    static string Enc(string s){return Uri.EscapeDataString(s);}
    internal static string Safe(string raw){
        Uri uri;
        if(String.IsNullOrWhiteSpace(raw)||raw.Length>2048||raw.Any(Char.IsControl)||raw.Contains("\\")||
            !Uri.TryCreate(raw,UriKind.Absolute,out uri)||uri.Scheme!="https"||uri.UserInfo!=""||!uri.IsDefaultPort||
            uri.IsLoopback||uri.HostNameType!=UriHostNameType.Dns||!uri.Host.Contains(".")||uri.Host.EndsWith(".local"))return null;
        return uri.AbsoluteUri;
    }
    static string FixedName(Intent q){return q.Known==null?q.Name:q.Known.Display;}
    static Entry Page(Intent q,string channel,string page,string os,string vendor="",string version="",bool risk=false){
        return new Entry{Type="在线",Name=FixedName(q),Key=channel+"|"+page+"|"+version,Source=channel,Page=page,Target=new Uri(page).IdnHost,
            Version=version,Platform=os,Vendor=vendor,Risk=risk,Loaded=true,Rank=risk?5:0};
    }
    internal sealed class MirrorCandidate {
        internal string Url, SourceName, Note;
        internal bool Enabled=true;
    }
    // Only exact verified same-file mirrors are mapped, and ONLY when a valid 64-hex upstream SHA-256 is known.
    // Docker Desktop intentionally has NO mirror mapping (no authoritative domestic same-file mirror).
    internal static MirrorCandidate ResolveMirror(string officialUrl, string expectedSha256) {
        if (VerificationPolicy.NormalizeSha256(expectedSha256) == null) return null;
        string safe = Safe(officialUrl);
        if (safe == null) return null;
        Uri u = new Uri(safe);
        if (u.Query.Length > 0 || u.Fragment.Length > 0) return null;
        string host = u.IdnHost.ToLowerInvariant();
        string path = u.AbsolutePath;
        if (path.Contains("..")) return null;
        MirrorCandidate found = null;
        if (host == "nodejs.org" && Regex.IsMatch(path, @"^/dist/(v\d+\.\d+\.\d+)/node-\1-[A-Za-z0-9._+-]+\.(msi|zip)$", RegexOptions.IgnoreCase)) {
            found = new MirrorCandidate {
                Url = "https://mirrors.cloud.tencent.com/nodejs-release" + path.Substring("/dist".Length),
                SourceName = "腾讯云镜像",
                Note = "nodejs.org/dist 同文件镜像 · 须与原始发布记录或包管理器清单比对 SHA-256"
            };
        } else if ((host == "go.dev" || host == "dl.google.com") && Regex.IsMatch(path, @"^(?:/dl|/go)/go\d+\.\d+(?:\.\d+)?\.windows-[A-Za-z0-9._+-]+\.(msi|zip)$", RegexOptions.IgnoreCase)) {
            string file = path.Substring(path.LastIndexOf('/') + 1);
            found = new MirrorCandidate {
                Url = "https://mirrors.aliyun.com/golang/" + file,
                SourceName = "阿里云镜像",
                Note = "go.dev/dl 同文件镜像 · 须与原始发布记录或包管理器清单比对 SHA-256"
            };
        } else {
            Match git = Regex.Match(path, @"^/git-for-windows/git/releases/download/(v\d+\.\d+\.\d+(?:\.windows\.\d+)?)/([A-Za-z0-9._+-]+\.(?:exe|7z\.exe|zip))$", RegexOptions.IgnoreCase);
            if (host == "github.com" && git.Success) {
                found = new MirrorCandidate {
                    Url = "https://repo.huaweicloud.com/git-for-windows/" + git.Groups[1].Value + "/" + git.Groups[2].Value,
                    SourceName = "华为云镜像",
                    Note = "Git for Windows 同文件镜像 · 须与原始发布记录或包管理器清单比对 SHA-256"
                };
            } else if ((host == "www.python.org" || host == "python.org") && Regex.IsMatch(path, @"^/ftp/python/(\d+\.\d+\.\d+)/python-\1(?:-amd64|-arm64)?\.exe$", RegexOptions.IgnoreCase)) {
                found = new MirrorCandidate {
                    Url = "https://repo.huaweicloud.com" + path.Substring("/ftp".Length),
                    SourceName = "华为云镜像",
                    Note = "python.org/ftp 同文件镜像 · 须与原始发布记录或包管理器清单比对 SHA-256"
                };
            } else {
                Match temurin = Regex.Match(path, @"^/adoptium/temurin(\d+)-binaries/releases/download/[^/]+/(OpenJDK\d+U-(jdk|jre)_(x64|aarch64)_windows_hotspot_[A-Za-z0-9._+-]+\.(?:msi|zip))$", RegexOptions.IgnoreCase);
                if (host == "github.com" && temurin.Success) {
                    string major = temurin.Groups[1].Value;
                    string file = temurin.Groups[2].Value;
                    string kind = temurin.Groups[3].Value.ToLowerInvariant();
                    string arch = temurin.Groups[4].Value.ToLowerInvariant();
                    found = new MirrorCandidate {
                        Url = "https://mirrors.tuna.tsinghua.edu.cn/Adoptium/" + major + "/" + kind + "/" + arch + "/windows/" + file,
                        SourceName = "清华 TUNA 镜像", Enabled=false,
                        Note = "Adoptium/Temurin 同文件镜像候选（待实测） · 须与原始发布记录或包管理器清单比对 SHA-256"
                    };
                }
            }
        }
        return found != null && Safe(found.Url) != null ? found : null;
    }
    internal static string UpstreamChecksumUrl(string officialUrl) {
        string safe = Safe(officialUrl);
        if (safe == null) return null;
        Uri u = new Uri(safe);
        string host = u.IdnHost.ToLowerInvariant();
        string path = u.AbsolutePath;
        if (path.Contains("..")) return null;
        Match node = Regex.Match(path, @"^/dist/(v\d+\.\d+\.\d+)/node-", RegexOptions.IgnoreCase);
        if (host == "nodejs.org" && node.Success)
            return "https://nodejs.org/dist/" + node.Groups[1].Value + "/SHASUMS256.txt";
        if ((host == "go.dev" || host == "dl.google.com") && Regex.IsMatch(path, @"^(?:/dl|/go)/go\d+\.\d+", RegexOptions.IgnoreCase))
            return "https://go.dev/dl/?mode=json";
        if ((host == "www.python.org" || host == "python.org") && Regex.IsMatch(path, @"^/ftp/python/\d+\.\d+\.\d+/", RegexOptions.IgnoreCase))
            return "https://www.python.org/downloads/release/python-"+path.Split('/')[3].Replace(".","")+"/";
        Match gh = Regex.Match(path, @"^/([^/]+/[^/]+)/releases/download/([^/]+)/", RegexOptions.IgnoreCase);
        if (host == "github.com" && gh.Success) {
            if (path.IndexOf("/adoptium/temurin", StringComparison.OrdinalIgnoreCase) == 0)
                return safe + ".sha256.txt";
            return "https://github.com/" + gh.Groups[1].Value + "/releases/tag/" + gh.Groups[2].Value;
        }
        if (host == "desktop.docker.com")
            return "https://docs.docker.com/desktop/release-notes/";
        return null;
    }
    internal static void AttachMirror(Entry e) {
        if (e == null) return;
        e.MirrorSource=e.MirrorUrl=e.MirrorNote=null;
        if(e.Risk||!Transfer.Eligible(e))return;
        MirrorCandidate m = ResolveMirror(e.Url, e.Hash);
        if (m == null||!m.Enabled) return;
        e.MirrorUrl = m.Url;
        e.MirrorSource = m.SourceName;
        e.MirrorNote = m.Note;
    }
    static readonly HashSet<string> StoreCatalog = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "VS Code", "Visual Studio Code", "Node.js", "Python", "Telegram", "Firefox",
        "Obsidian", "Bitwarden", "VLC", "Docker Desktop", "QQ", "WeChat", "DingTalk", "Feishu", "Bilibili"
    };
    internal static string StoreSearchUrl(Product p) {
        if (p == null || !StoreCatalog.Contains(p.Name)) return null;
        return "https://apps.microsoft.com/search?query=" + Enc(p.Name);
    }
    internal static List<Entry> DirectoryPages(Intent q){
        var r=new List<Entry>();
        var p=q.Known;
        if(p!=null){
            if(Safe(p.Home)!=null){
                var page=Page(q,p.Id=="redalert2"?"Steam 商店":p.HasWebsite?"官网":"项目主页",p.DownloadPage(q.Platform),q.Platform);
                if(p.Id=="redalert2"){page.Platform="Windows";page.Extra="EA 发行 · 商店页面，安装可能需要购买或登录";}
                if(p.Id=="ciscopackettracer")page.Extra="Cisco Networking Academy · 桌面版，下载可能需要登录";
                r.Add(page);
            }
            if(q.Platform=="Windows"||q.Platform=="全部"){
                string store=StoreSearchUrl(p);
                if(store!=null){
                    var st=Page(q,"Microsoft Store",store,"Windows","Microsoft");
                    st.StoreUrl=store;
                    st.Extra="微软商店搜索入口 · 请核对发布者";
                    r.Add(st);
                }
            }
            if(p.Android!=""&&p.Id!="packfinder"&&(q.Platform=="Android"||q.Platform=="全部")){
                var item=Page(q,"Google Play","https://play.google.com/store/apps/details?id="+Enc(p.Android),"Android");
                item.Package=p.Android;r.Add(item);
            }
        }
        string repo=Project(q);
        if(repo!=null){
            var web=Page(q,"GitHub",Github+repo+"/releases",q.Platform,repo.Split('/')[0],"",q.Known==null);
            web.Target=repo;web.Extra="所有发布记录";r.Add(web);
        }
        return r;
    }
    internal static string Project(Intent q){
        string name=q.Known==null?q.Name:q.Known.Repo;
        return Regex.IsMatch(name,@"^[a-zA-Z0-9][\w.-]{0,79}/[\w][\w.-]{0,99}$")?name:null;
    }
    internal static List<Entry> ParseVersions(string text,Entry parent){
        var rows=new List<Entry>();
        bool table=false;
        foreach(string raw in text.Split('\n')){
            string v=raw.Trim();
            if(v.StartsWith("---")){table=true;continue;}
            if(!table||!Regex.IsMatch(v,@"^v?\d[\w.+-]{0,64}$",RegexOptions.IgnoreCase))continue;
            rows.Add(new Entry{Type="在线",Name=parent.Name,Target=parent.Target,Key="p:"+parent.Target+"|"+v,
                Platform="Windows",Version=v,Rank=parent.Rank,Preview=Releases.IsPreview(v)||Releases.IsPreview(parent.Name)});
        }
        return rows;
    }
    internal static List<Entry> Versions(Entry parent,CancellationToken ct){
        string data=Engine.Run(Engine.PackageArgs("show",parent)+" --versions",ct,40);
        return ParseVersions(data,parent);
    }
    internal static List<Entry> Apple(Intent q,CancellationToken ct){
        var obj=(Map)Json(Get("https://itunes.apple.com/search?term="+Enc(q.Name)+"&entity=software&country=cn&limit=12",ct));
        var r=new List<Entry>();
        foreach(var m in Many(obj["results"])){
            string url=Safe(Field(m,"trackViewUrl"));
            if(url==null||new Uri(url).Host!="apps.apple.com")continue;
            string name=Field(m,"trackName"),id=Field(m,"bundleId");
            if(name==""||(!q.Query.Match(name)&&!q.Query.Match(id)))continue;
            var e=Page(q,"App Store",url,"iOS",Field(m,"sellerName"),Field(m,"version"));
            e.Name=name;e.Package=id;e.Target=id;e.Stamp=Field(m,"currentVersionReleaseDate").Split('T')[0];e.Rank=q.Query.Score(name);
            long.TryParse(Field(m,"fileSizeBytes"),out e.Bytes);
            if(q.Known!=null&&q.Known.Id=="wechat"&&id.Equals("com.tencent.xin",StringComparison.OrdinalIgnoreCase))e.Product=q.Known.Display;
            r.Add(e);
        }
        return r;
    }
    internal static string AndroidId(Intent q){
        return q.Known!=null?q.Known.Android:Regex.IsMatch(q.Name,@"^[a-zA-Z]\w*(?:\.\w+){2,}$")?q.Name:"";
    }
    internal static List<Entry> Droid(Intent q,CancellationToken ct){
        string id=AndroidId(q);
        var r=new List<Entry>();
        if(id=="")return r;
        Map obj;
        try{obj=(Map)Json(Get("https://f-droid.org/api/v1/packages/"+Enc(id),ct));}
        catch(HttpRequestException){return r;}
        if(Field(obj,"packageName")!=id)return r;
        foreach(var pkg in Many(obj["packages"]).Take(100)){
            string version=Field(pkg,"versionName"),code=Field(pkg,"versionCode");
            if(!Regex.IsMatch(code,@"^\d+$"))continue;
            var item=Page(q,"F-Droid","https://f-droid.org/packages/"+id+"/","Android","",version);
            item.Target=id;item.Package=id;item.Extra="F-Droid 构建 · "+code;
            item.Key+="|"+code;
            if(Field(obj,"suggestedVersionCode")!=""&&CompareCode(code,Field(obj,"suggestedVersionCode"))>0)item.Preview=true;
            r.Add(item);
        }
        return r;
    }
    static int CompareCode(string a,string b){
        long x,y;return long.TryParse(a,out x)&&long.TryParse(b,out y)?x.CompareTo(y):0;
    }
    internal static string RiskCategory(string host,string title){
        if(Regex.IsMatch(host,@"(?i)(^|\.)(?:pan\.baidu\.com|pan\.quark\.cn|aliyundrive\.com|alipan\.com|lanzou\w?\.com|123pan\.com|drive\.google\.com|mega\.nz|cloud\.189\.cn|mediafire\.com)$")||
           Regex.IsMatch(title,"网盘|提取码|蓝奏云"))return "网盘分享";
        if(Regex.IsMatch(host,@"(?i)(^|\.)(?:bbs|forum|forums|reddit|zhihu|52pojie|v2ex|tieba|coolapk|csdn|discuz)\.")||Regex.IsMatch(title,"论坛|帖子|社区分享"))return "论坛帖子";
        if(host=="github.com")return "其他 GitHub 仓库";
        return "第三方网站";
    }
    static bool Relevant(Intent q,string title){
        return q.Query.Match(title)||q.Known!=null&&q.Known.Names.Any(n=>Query.Norm(title).Contains(Query.Norm(n)));
    }
    internal static string PlatformIn(string title){
        bool win=Regex.IsMatch(title,@"(?i)Windows|Win\d{1,2}\b|\bPC\b|电脑版|桌面版|\.msi\b|\.exe\b");
        bool android=Regex.IsMatch(title,@"(?i)Android|安卓|\.?apk\b");
        bool ios=Regex.IsMatch(title,@"(?i)\biOS\b|iPhone|iPad|苹果版|\bipa\b");
        if(new[]{win,android,ios}.Count(x=>x)>1)return "多平台";
        if(android)return "Android";if(ios)return "iOS";if(win)return "Windows";
        if(Regex.IsMatch(title,@"(?i)\bmac(?:OS)?\b|\bLinux\b|\.dmg\b"))return "其他";
        return "未知";
    }
    static bool Suitable(string title,Intent q){
        string os=PlatformIn(title);
        return os!="其他"&&(q.Platform=="全部"||os=="未知"||os=="多平台"||q.Platform==os);
    }
    internal static List<Entry> ParseSearch(string text,Intent q){
        var rows=new List<Entry>();
        foreach(Match m in Regex.Matches(text,@"(?is)<a\b(?=[^>]*class\s*=\s*['""][^'""]*result__a\b)[^>]*?\bhref\s*=\s*['""]([^'""]+)['""][^>]*>(.*?)</a>")){
            string raw=WebUtility.HtmlDecode(m.Groups[1].Value);
            var redirect=Regex.Match(raw,@"^(?:https:)?//(?:\w+\.)?duckduckgo\.com/l/\?.*?\buddg=([^&]+)");
            string url=Safe(redirect.Success?WebUtility.UrlDecode(redirect.Groups[1].Value):raw);
            string title=Clean(WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value,"<[^>]+>","")));
            if(url==null||title.Length>240||!Relevant(q,title)||!Suitable(title,q))continue;
            string domain=new Uri(url).IdnHost;
            if(q.Known!=null&&(domain==new Uri(q.Known.Home).IdnHost&&domain!="github.com"||
               q.Known.Repo!=""&&url.StartsWith(Github+q.Known.Repo+"/",StringComparison.OrdinalIgnoreCase)))continue;
            var item=Page(q,RiskCategory(domain,title),url,PlatformIn(title),"",Releases.FromTitle(title),true);
            item.Extra=title;item.Preview=Releases.IsPreview(title);item.Key="web|"+url;rows.Add(item);
        }
        return rows;
    }
    internal static List<Entry> Search(Intent q,string suffix,CancellationToken ct){
        string key=q.Name+" "+(q.Platform=="全部"?"":q.Platform+" ")+q.Version+" "+suffix;
        string html=Get("https://html.duckduckgo.com/html/?q="+Enc(key),ct);
        if(Regex.IsMatch(html,"(?i)anomaly-modal|challenge-form|unfortunately, bots"))throw new IOException("请求受限");
        return ParseSearch(html,q);
    }
    internal static List<Entry> Archive(Intent q,CancellationToken ct){
        var rows=new List<Entry>();
        string title=Regex.Replace(q.Known==null?q.Name:q.Known.Name,@"[^\p{L}\p{N} +.-]"," ").Trim();
        if(title=="")return rows;
        string data=Get("https://archive.org/advancedsearch.php?q="+Enc("title:\""+title+"\" AND mediatype:software AND -identifier:github.com*")+
            "&fl%5B%5D=identifier&fl%5B%5D=title&fl%5B%5D=creator&rows=32&output=json",ct);
        var obj=(Map)Json(data);
        foreach(var file in Many(((Map)obj["response"])["docs"])){
            string id=Field(file,"identifier"),name=Field(file,"title");
            if(!Regex.IsMatch(id,@"^\w[\w.-]{1,180}$")||!Relevant(q,name)||!Suitable(name,q)||name.Length>200||name.StartsWith("github.com-"))continue;
            var e=Page(q,"互联网存档","https://archive.org/details/"+Enc(id),PlatformIn(name),"",Releases.FromTitle(name),true);
            e.Extra=name;e.Preview=Releases.IsPreview(name);
            rows.Add(e);
        }
        return rows.OrderByDescending(e=>e.Version!=""&&Releases.Matches(e.Version,q.Version)).ThenByDescending(e=>Releases.SortKey(e.Version)).Take(8).ToList();
    }

    internal class Tag {
        public string Name,Date;
        public bool Pre;
        public string Version{get{return Releases.Clean(Name);}}
    }
    internal static List<Tag> Tags(string data,string repo){
        var tags=new List<Tag>();
        if(data.TrimStart().StartsWith("<")&&data.Contains("<feed")&&data.Contains("http://www.w3.org/2005/Atom")){
            using(var reader=XmlReader.Create(new StringReader(data),new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=Limit})){
                foreach(var item in XDocument.Load(reader).Descendants().Where(e=>e.Name.LocalName=="entry")){
                    var link=item.Elements().Where(e=>e.Name.LocalName=="link").Select(e=>(string)e.Attribute("href")).FirstOrDefault();
                    string prefix=Github+repo+"/releases/tag/";
                    if(link==null||!link.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
                    string name=Uri.UnescapeDataString(link.Substring(prefix.Length));
                    if(!ValidTag(name))continue;
                    string title=item.Elements().Where(e=>e.Name.LocalName=="title").Select(x=>x.Value).FirstOrDefault();
                    string date=item.Elements().Where(e=>e.Name.LocalName=="updated").Select(x=>x.Value).FirstOrDefault();
                    tags.Add(new Tag{Name=name,Date=(date??"").Split('T')[0],Pre=Releases.IsPreview(name)||Releases.IsPreview(title)});
                }
            }
        }else{
            foreach(string block in Regex.Split(data,@"(?i)<section\b").Skip(1)){
                var m=Regex.Match(block,@"(?i)href=""/"+Regex.Escape(repo)+@"/releases/tag/([^""?#]+)""");
                if(!m.Success)continue;
                string name=Uri.UnescapeDataString(m.Groups[1].Value);
                if(!ValidTag(name))continue;
                var time=Regex.Match(block,@"(?i)<relative-time [^>]*datetime=""(\d{4}-\d\d-\d\d)");
                tags.Add(new Tag{Name=name,Date=time.Groups[1].Value,Pre=Releases.IsPreview(name)||
                    Regex.IsMatch(block,@"(?i)>\s*Pre-release\s*</span>|class=""Link--primary Link"">[^<]*(?:alpha|beta|preview|nightly)")});
            }
        }
        return tags;
    }
    static bool ValidTag(string name){return Regex.IsMatch(name,@"^[a-zA-Z0-9][\w.+-]{0,89}$");}
    static string AssetOS(string name){
        if(Regex.IsMatch(name,@"(?i)\.(exe|msix|msi|msixbundle|appx|appxbundle)$"))return "Windows";
        if(Regex.IsMatch(name,@"(?i)\.apk$"))return "Android";
        if(Regex.IsMatch(name,@"(?i)\.ipa$"))return "iOS";
        if(Regex.IsMatch(name,@"(?i)(win(?:32|64|dows)|portable).*\.(?:7z|zip)$")&&!Regex.IsMatch(name,@"(?i)source|symbols|debug|pdb"))return "Windows";
        return null;
    }
    static Entry Asset(Intent q,string repo,Tag tag,string file,string link,string digest,long size){
        string os=AssetOS(file);
        if(os==null||q.Platform!="全部"&&q.Platform!=os||Safe(link)==null||!link.StartsWith(Github+repo+"/releases/download/"+Enc(tag.Name)+"/",StringComparison.OrdinalIgnoreCase))return null;
        string version=tag.Version;
        if(repo.Equals("Qihe72/PackFinder",StringComparison.OrdinalIgnoreCase)){
            string real=Releases.FromTitle(Path.GetFileNameWithoutExtension(file));
            if(real!="")version=real;
        }
        var e=Page(q,"GitHub",Github+repo+"/releases/tag/"+Enc(tag.Name),os,repo.Split('/')[0],version,q.Known==null);
        e.Key="asset|"+link;e.Target=repo;e.Extra=file;e.Stamp=tag.Date;
        e.Url=link;e.Bytes=size;e.Preview=tag.Pre||Releases.IsPreview(file);
        if(Regex.IsMatch(digest??"",@"^[a-fA-F0-9]{64}$"))e.Hash=digest;
        e.OfflineAllowed=!e.Risk&&e.Hash!=null;
        if(e.OfflineAllowed)AttachMirror(e);
        return e;
    }
    internal static List<Entry> ParseAssets(string html,Intent q,string repo,Tag tag){
        var rows=new List<Entry>();
        foreach(string li in Regex.Split(html,@"(?i)</li>")){
            var m=Regex.Match(li,@"(?i)<a\s[^>]*?href=""(/"+Regex.Escape(repo)+@"/releases/download/[^""]+)""");
            if(!m.Success)continue;
            string link="https://github.com"+WebUtility.HtmlDecode(m.Groups[1].Value);
            string file=Uri.UnescapeDataString(link.Split('/').Last());
            var sha=Regex.Match(li,@"(?i)sha256:([a-f0-9]{64})\b");
            var item=Asset(q,repo,tag,file,link,sha.Groups[1].Value,0);
            if(item!=null){
                var size=Regex.Match(li,@"(?i)>\s*(\d+(?:\.\d+)?\s+(?:B|KB|MB|GB))\s*</span>");
                if(size.Success)item.SizeText="约 "+size.Groups[1].Value;
                rows.Add(item);
            }
        }
        return rows;
    }
    static List<Entry> ApiReleases(string body,Intent q,string repo){
        var result=new List<Entry>();
        foreach(var release in Many(Json(body))){
            string name=Field(release,"tag_name");
            if(!ValidTag(name)||Field(release,"draft")=="True")continue;
            var tag=new Tag{Name=name,Date=Field(release,"published_at").Split('T')[0],
                Pre=Field(release,"prerelease")=="True"||Releases.IsPreview(name)};
            foreach(var asset in Many(release["assets"])){
                long size;long.TryParse(Field(asset,"size"),out size);
                var e=Asset(q,repo,tag,Field(asset,"name"),Field(asset,"browser_download_url"),
                    Regex.Replace(Field(asset,"digest"),"^sha256:",""),size);
                if(e!=null)result.Add(e);
            }
        }
        return result;
    }
    internal static List<Entry> GithubReleases(Intent q,bool deep,CancellationToken ct,Action<List<Entry>> found){
        var rows=new List<Entry>();string repo=Project(q);
        if(repo==null)return rows;
        try{
            rows=ApiReleases(Get("https://api.github.com/repos/"+repo+"/releases?per_page="+(deep?"50":"24"),ct),q,repo);
            if(rows.Count>0&&(q.Version==""||rows.Any(e=>Releases.Matches(e.Version,q.Version))))return rows;
        }catch(Exception){ct.ThrowIfCancellationRequested();}
        string url=Github+repo+"/releases";
        var tags=new List<Tag>();
        try{
            for(int i=0;i<(deep?4:q.Version!=""?2:1);i++){
                var chunk=Tags(Get(url+(i==0?"":"?after="+Enc(tags.Last().Name)),ct),repo);
                if(chunk.Count==0||tags.Any(t=>t.Name==chunk.Last().Name))break;
                tags.AddRange(chunk);
                if(q.Version!=""&&chunk.Any(t=>Releases.Matches(t.Version,q.Version)))break;
            }
        }catch(Exception){ct.ThrowIfCancellationRequested();}
        if(tags.Count==0)tags=Tags(Get(url+".atom",ct),repo);
        if(tags.Count==0)throw new IOException("未读取到版本记录");
        if(ValidTag(q.Version)&&q.Version.Contains(".")&&!tags.Any(t=>Releases.Matches(t.Version,q.Version))){
            tags.Add(new Tag{Name="v"+q.Version,Pre=Releases.IsPreview(q.Version)});
            tags.Add(new Tag{Name=q.Version,Pre=Releases.IsPreview(q.Version)});
        }
        var selected=tags.OrderByDescending(t=>q.Version!=""&&Releases.Matches(t.Version,q.Version))
            .ThenBy(t=>t.Pre).Take(deep?15:q.History?8:4).ToList();
        var first=tags.FirstOrDefault(t=>!t.Pre);
        if(first!=null&&!selected.Contains(first))selected.Insert(0,first);
        int failures=0;
        foreach(var tag in selected){
            ct.ThrowIfCancellationRequested();
            try{
                string data=Get(url+"/expanded_assets/"+Enc(tag.Name),ct);
                var assets=ParseAssets(data,q,repo,tag);
                if(assets.Count>0){
                    rows.AddRange(assets);
                    if(found!=null)found(assets);
                }
            }catch(Exception){ct.ThrowIfCancellationRequested();if(++failures>=3)break;}
        }
        if(failures>=3&&rows.Count==0)throw new IOException("附件不可用");
        return rows;
    }
}
}
