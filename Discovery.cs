using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
namespace PackFinder {
public class Product {
    public string[] Names;
    public string Home,Android,Winget,Repo;
    public string Name{get{return Names[0];}}
    public string Display{get{return Id=="ciscopackettracer"?Name:Names.Skip(1).FirstOrDefault(n=>Regex.IsMatch(n,@"[\u4e00-\u9fff]"))??Name;}}
    public string Id{get{return Query.Norm(Name);}}
    public string DownloadPage(string platform){
        if(Id=="wechat"&&platform=="Windows")return "https://pc.weixin.qq.com/";
        return Home;
    }
    public bool HasWebsite{get{return Id!="redalert2"&&Sources.Safe(Home)!=null&&!new Uri(Home).IdnHost.Equals("github.com",StringComparison.OrdinalIgnoreCase);}}
    internal static readonly List<Product> All=Load();
    static List<Product> Load(){
        var result=new List<Product>();
        using(var s=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Products.tsv"),Encoding.UTF8)){
            while(!s.EndOfStream){
                var line=s.ReadLine();
                if(String.IsNullOrWhiteSpace(line))continue;
                var parts=(line+"\t\t\t\t").Split('\t');
                result.Add(new Product{Names=parts[0].Split('|'),Home=parts[1],Android=parts[2],Winget=parts[3],Repo=parts[4]});
            }
        }
        return result;
    }
    static readonly Dictionary<string,Product> Codes=LoadCodes();
    static readonly Dictionary<string,Product> Alias=LoadAliases();
    static Dictionary<string,Product> LoadCodes(){
        var map=new Dictionary<string,Product>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in All)foreach(string key in new[]{p.Android,p.Winget,p.Repo})if(key.Length>0)map[key]=p;
        map["Tencent.WeChat"]=map["Tencent.WeChat.Universal"];
        return map;
    }
    static Dictionary<string,Product> LoadAliases(){
        var map=new Dictionary<string,Product>();
        foreach(var p in All)foreach(var name in p.Names)map[Query.Norm(name)]=p;
        return map;
    }
    public static Product Find(string s){
        if(String.IsNullOrWhiteSpace(s))return null;
        Product match;
        return Codes.TryGetValue(s,out match)||Alias.TryGetValue(Query.Norm(s),out match)?match:null;
    }
}
public class Intent {
    public string Raw,Name,Version="",Platform;
    public bool Local,History,FileName,Installed,ExplicitPlatform,Latest;
    public Product Known;
    public Query Query;
    public string Summary{get{return String.Join("  ·  ",new[]{Name,Platform,Version!=""?"指定 "+Version:History?"版本历史":Installed?"已安装":Local?"仅本机":"稳定版优先"}.Where(x=>!String.IsNullOrEmpty(x)));}}
    public Intent(string input,string platform="Windows",bool history=false){
        Raw=(input??"").Trim(); Platform=platform; History=history;
        string q=Raw.TrimEnd('\\','/');
        FileName=Regex.IsMatch(q,@"(?i)\.(?:exe|msi|msix|appx|msixbundle|appxbundle|msu|zip|rar|7z|apk|ipa|apks|apkm|xapk)$");
        if(FileName){
            Local=true;Platform=PackageInspector.Platform(q);ExplicitPlatform=true;
            q=q.Split('/','\\').Last();
        }else if(Product.Find(q)==null && !Regex.IsMatch(q,@"^[\w.-]+/[\w.-]+$")){
            const string local=@"(?:我(?:已(?:经)?)?|已|之前|以前|曾经)?下载过的?|本机(?:上)?的?|本地的?|已下载的?|下载记录";
            const string installed=@"已安装的?|装过的";
            const string old=@"历史版本?|旧版本?|往期版本?|过往版本?|老版本?|(?i:\bhistory\b)";
            const string latest=@"最新(?:稳定)?版本?|最新|正式版|稳定版|(?i:\blatest\b)";
            Local=Regex.IsMatch(q,local);Installed=Regex.IsMatch(q,installed);
            History|=Regex.IsMatch(q,old);Latest=Regex.IsMatch(q,latest);
            q=Regex.Replace(q,local+"|"+installed+"|"+old+"|"+latest," ").Trim();
            var target=Regex.Match(q,@"(?i)(安卓版?|安卓|Android版?|iOS版?|iPhone版?|苹果版|Windows版?|电脑版|PC版|Win版)(?=$|\s|\d|[\u4e00-\u9fff])");
            if(target.Success && target.Length!=q.Length && !Regex.IsMatch(q,@"(?i)^(?:android studio|windows terminal|windows powershell|windows sdk)\b")){
                string t=target.Value.ToLowerInvariant();
                Platform=Regex.IsMatch(t,"安卓|android")?"Android":Regex.IsMatch(t,"苹果|ios|iphone")?"iOS":"Windows";
                ExplicitPlatform=true;
                q=q.Remove(target.Index,target.Length).Trim();
            }
            q=Regex.Replace(q,@"^(?:帮我找一下|帮我找|我想下载|查找|下载)\s*|\s*(?:安装包|下载|官网(?:下载)?|官方网站)$","").Trim();
            if(Product.Find(q)==null&&!Regex.IsMatch(q,@"(?i)^(?:microsoft\s*365|office\s*(?:365|20\d\d)|python\s*3|windows\s*1[01])$")){
                var v=Regex.Match(q,@"(?i)(?:\s+|(?<=[\u4e00-\u9fff])|[版本@]|(?=v\d))v?(\d{1,6}(?:\.\d{1,7}){0,4})(?:\.x)?(?:[- ]?((?:beta|rc|alpha|preview)\.?\d*))?(?:版本?)?$");
                if(v.Success&&v.Index>0){
                    Version=v.Groups[1].Value+(v.Groups[2].Success?"-"+v.Groups[2].Value:"");History=true;
                    q=q.Substring(0,v.Index).Trim().TrimEnd('版','本').Trim();
                }
            }
        }
        Name=q; Known=Product.Find(q); Query=new Query(Known==null?q:Known.Name);
        if(Known!=null){
            if(Known.Id=="redalert2")Query.Terms=Known.Names.Select(PackFinder.Query.Norm).ToArray();
            Query.Terms=Query.Terms.Concat(new[]{Known.Android,Known.Winget,q}.Where(x=>!String.IsNullOrWhiteSpace(x)).Select(PackFinder.Query.Norm)).Distinct().ToArray();
        }
    }
    public bool Fits(Entry e){
        if(Local&&e.Type!="本地"||Installed&&e.Type!="已装")return false;
        if(e.Type=="本地"&&!ExplicitPlatform&&Platform=="Windows")return true;
        return Platform=="全部"||e.SystemName==Platform||e.SystemName=="多平台"||e.SystemName=="未知";
    }
}
public static class Releases {
    public static bool IsPreview(string v){
        return Regex.IsMatch(v??"", @"(?i)alpha|beta|preview|nightly|canary|insider|pre-?release|snapshot|测试|预览|(?:^|[\d._ -])(?:rc|dev|pre)(?=$|[^a-z])");
    }
    public static string Clean(string raw){
        string s=(raw??"").Trim();
        return Regex.Replace(s,@"(?i)^(?:(?:release|mobile|windows|android|ios)[-_/ ])?v(?=\d)","");
    }
    // Numeric comparison handles 4.10 > 4.9. Preserve original form for package commands.
    public static string Number(string v){
        return Regex.Match(Clean(v),@"^\d{1,9}(?:\.\d{1,9}){0,6}(?!\d)").Value;
    }
    public static string Key(string v){
        string text=Clean(v).ToLowerInvariant();
        var m=Regex.Match(text,@"^\d+(?:\.\d+)*$");
        if(!m.Success)return text;
        var a=text.Split('.').ToList();
        while(a.Count>2&&a.Last()=="0")a.RemoveAt(a.Count-1);
        return String.Join(".",a);
    }
    public static string SortKey(string v){
        return Regex.Replace(Clean(v).ToLowerInvariant(),@"\d+",m=>m.Value.PadLeft(12,'0'));
    }
    public static bool Matches(string v,string requested){
        if(String.IsNullOrEmpty(requested))return true;
        string a=Clean(v).ToLowerInvariant(),b=Clean(requested).ToLowerInvariant();
        if(IsPreview(b))return a==b||a.StartsWith(b+".");
        return a==b||a.StartsWith(b+".")||a.StartsWith(b+"-")||a.StartsWith(b+"+")||Key(a)==Key(b);
    }
    public static string FromTitle(string title){
        var match=Regex.Match(title??"", @"(?i)(?<![\d.])v?(\d{1,5}(?:\.\d{1,6}){1,4}(?:[-.]?(?:rc|beta|alpha|preview)\.?\d*)?)(?!\d|\.\d)");
        return match.Groups[1].Value;
    }
    internal static int Trust(Entry e){
        if(e.Risk)return 9;
        if(e.Source=="官网")return -1;
        if(e.Type=="本地")return e.FolderOnly?8:5;
        if(e.Type=="已装")return 6;
        if(e.Source=="GitHub"&&e.Url!=null)return 0;
        if(e.IsWinget)return 1;
        return 2;
    }
}
public sealed class VersionLine {
    public string Version;
    public List<Entry> Items;
    public bool Preview{get{return Releases.IsPreview(Version)||Items.Any(x=>x.Preview&&!x.Risk)&&!Items.Any(x=>x.Type=="在线"&&!x.Risk&&!x.Preview);}}
    public bool Unverified{get{return Items.All(x=>x.Risk||x.FolderOnly||x.ByName||x.Guess);}}
    public bool Released{get{return Items.Any(x=>x.Type=="在线"&&!x.Risk&&Releases.Number(x.Version)!="");}}
    public bool Local{get{return Items.Any(x=>x.Type=="本地"&&!x.FolderOnly);}}
    public Entry Preferred{get{return Items.OrderBy(x=>x.Preview&&!Preview?1:0).ThenBy(Releases.Trust).ThenBy(x=>Regex.IsMatch(x.Extra??x.Name??"","(?i)arm64|ia32|x86(?!_64)")?1:0).First();}}
}
public sealed class AppGroup {
    public string Id,Name,Platform,Caption;
    public int Order;
    public List<Entry> Items=new List<Entry>();
    public List<VersionLine> Versions;
    public VersionLine Recommended,Latest;
    public Entry Overview;
    public List<Entry> Loose;
    public Entry Website{get{return Loose.FirstOrDefault(e=>!e.Risk&&e.Source=="官网"&&Sources.Safe(e.Page)!=null);}}
    public static string CleanName(Entry e){
        string name=String.IsNullOrWhiteSpace(e.Product)?e.Name:e.Product;
        if(String.IsNullOrEmpty(name))return "";
        if(e.Type=="本地")name=Regex.Replace(name,@"(?i)^[a-f0-9]{8}-|\.(exe|msi|msix|apk|xapk|apks|ipa)$","");
        return Regex.Replace(name,@"(?i)(?:[ ._-]*(?:user)?(?:setup|installer|install|安装程序|安装包|x64|x86|arm64|win64|win32|windows|android|v?\d+\.\d+(?:\.\d+)*))+$","").Trim(' ','_','-','.');
    }
    static string Identity(Entry e,Intent q,out string name,out int order){
        string clean=CleanName(e);
        var product=Product.Find(e.Package)??Product.Find(e.Product)??Product.Find(clean);
        if(e.Type!="本地")product=Product.Find(e.Target)??product;
        if(e.FolderOnly||e.Risk){name=q.Known!=null?q.Known.Display:q.Name;order=4;return "query";}
        if(e.IsWinget&&product!=null&&product.Winget!=""&&Product.Find(e.Target)!=product||
           e.Type=="本地"&&product!=null&&product.Android!=""&&e.SystemName=="Android"&&!String.IsNullOrEmpty(e.Package)&&!product.Android.Equals(e.Package,StringComparison.OrdinalIgnoreCase)){
            name=clean;order=5;return "other:"+(e.IsWinget?e.Target:e.Package);
        }
        if(product==null&&e.Type=="本地"&&String.IsNullOrEmpty(e.Package)&&Regex.IsMatch(e.Product??"","(?i)^(?:google )?(?:installer|setup|install|安装程序)(?: .*)?$")){
            product=Product.Find(CleanName(new Entry{Type="本地",Name=e.Name}));
        }
        if(product!=null){
            name=product.Display;order=product==q.Known?0:3;
            return order==0?"query":"known:"+product.Id;
        }
        string token=Query.Norm(clean);
        bool precise=token!="" && (token==Query.Norm(q.Name)||q.Query.Score(clean)==0);
        if(e.Type=="在线"&&e.IsWinget&&q.Known!=null&&!String.IsNullOrEmpty(q.Known.Winget) &&
           !String.Equals(e.Target,q.Known.Winget,StringComparison.OrdinalIgnoreCase)&&e.Target!="Tencent.WeChat")precise=false;
        if(precise || q.Name.Equals(e.Target,StringComparison.OrdinalIgnoreCase)){
            name=q.Known==null?clean:q.Known.Display;order=0;return "query";
        }
        name=String.IsNullOrWhiteSpace(clean)?e.Name:clean;
        order=e.Rank>=4?6:3;
        return (e.Type=="在线"||e.Type=="已装"&&e.Key.StartsWith("i:"))?"id:"+e.Target:
            "local:"+(String.IsNullOrEmpty(e.Package)?(token==""?e.Key:token):e.Package);
    }
    public static List<AppGroup> Build(IEnumerable<Entry> items,Intent q){
        var groups=new Dictionary<string,AppGroup>(StringComparer.OrdinalIgnoreCase);
        var source=items.ToList();
        var duplicates=new HashSet<string>(source.Where(x=>x.IsWinget).GroupBy(x=>Query.Norm(CleanName(x)))
            .Where(g=>g.Select(x=>x.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count()>1).Select(g=>g.Key));
        foreach(var e in source){
            string name;int order;
            string id=Identity(e,q,out name,out order);
            if(e.IsWinget&&Product.Find(e.Target)==null&&duplicates.Contains(Query.Norm(CleanName(e)))){
                id="id:"+e.Target;name=e.Name+" · "+e.Target;order=3;
            }
            string os=(e.SystemName=="多平台"||e.SystemName=="未知")?q.Platform:e.SystemName;
            if(os=="全部")os="多平台";
            string key=id+"|"+os;
            AppGroup group;
            if(!groups.TryGetValue(key,out group)){
                group=new AppGroup{Id=key,Name=name,Platform=os,Order=order};
                groups[key]=group;
            }
            if(order<group.Order){group.Name=name;group.Order=order;}
            group.Items.Add(e);
        }
        foreach(var group in groups.Values)group.Finish(q);
        return groups.Values.OrderBy(g=>g.Order).ThenByDescending(g=>q.Version==""&&g.Website!=null).ThenByDescending(g=>g.Recommended!=null).ThenByDescending(g=>g.Platform==q.Platform).ThenBy(g=>g.Name).ToList();
    }
    void Finish(Intent q){
        Versions=Items.Where(e=>!e.FolderOnly&&Releases.Number(e.Version)!="")
            .GroupBy(e=>Releases.Key(e.Version))
            .Select(g=>new VersionLine{Version=Releases.Clean(g.First().Version),Items=g.OrderBy(Releases.Trust).ToList()})
            .OrderByDescending(l=>q.Version!=""&&Releases.Matches(l.Version,q.Version)).ThenBy(l=>l.Unverified)
            .ThenBy(l=>l.Preview).ThenByDescending(l=>l.Released).ThenByDescending(l=>Releases.SortKey(l.Version),StringComparer.Ordinal).ToList();
        Latest=Versions.Where(l=>l.Released&&!l.Preview).OrderByDescending(l=>Releases.SortKey(l.Version),StringComparer.Ordinal).FirstOrDefault();
        Recommended=q.Version==""?Latest:Versions.FirstOrDefault(l=>Releases.Matches(l.Version,q.Version)&&!l.Unverified &&(Releases.IsPreview(q.Version)||!l.Preview));
        Loose=Items.Where(e=>e.FolderOnly||Releases.Number(e.Version)=="").OrderBy(Releases.Trust).ToList();
        int local=Items.Count(e=>e.Type=="本地"),installed=Items.Count(e=>e.Type=="已装");
        Caption=String.Join("   ·   ",new[]{installed>0?"已安装":null,local>0?"本机 "+local:null,Versions.Count>0?Versions.Count+" 个版本":null,Items.All(e=>e.Risk||e.FolderOnly)?"待核实":Items.Select(e=>e.Channel).Distinct().Count()+" 个来源"}.Where(x=>x!=null));
        Overview=new Entry{Type="应用",Key="g:"+Id,Name=Name,Target=Caption,Platform=Platform,Group=this,Version=Recommended==null?"":Recommended.Version,Rank=Order};
    }
}
}
