using System;
using System.Linq;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace PackFinder {
internal sealed class PageLinks:Exception {
    internal Uri Page;
    internal int Denied;
    internal List<Uri> Links;
    internal PageLinks(Uri page,string html){
        Page=page;Links=Extract(page,html);
    }
    internal static bool Cisco(Uri u){
        return u.IdnHost=="netacad.com"||u.IdnHost.EndsWith(".netacad.com",StringComparison.OrdinalIgnoreCase);
    }
    internal const string CiscoDownloads="https://www.netacad.com/resources/lab-downloads";
    internal static bool PacketTracer(Uri u){
        return Cisco(u)&&(u.AbsolutePath.TrimEnd('/').EndsWith("/cisco-packet-tracer",StringComparison.OrdinalIgnoreCase)||u.AbsolutePath.TrimEnd('/').EndsWith("/resources/lab-downloads",StringComparison.OrdinalIgnoreCase));
    }
    internal static string Advice(Uri u){
        if(PacketTracer(u))return "这是 Cisco 网页，未取得公开直链。请到官方下载中心选择 Packet Tracer 的 Windows 版，按提示登录。开启扩展的「自动识别安装包」后，直接点网页下载即可。若需登录凭据，用浏览器下完再验真。";
        return "请在官网直接点下载。开启扩展「自动识别安装包」后会提示接力，无需复制链接。需要登录时也可在浏览器下完再验真。";
    }
    internal static List<Uri> Extract(Uri page,string html){
        var links=new List<Uri>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var limit=TimeSpan.FromMilliseconds(350);
        var tags=new Regex(@"(?is)<!--.*?-->|<(script|style|template)\b.*?</\1\s*>|<a\s[^<>]{1,8192}>",RegexOptions.CultureInvariant,limit);
        var href=new Regex(@"(?i)\shref\s*=\s*(?:""([^""]+)""|'([^']+)'|([^\s>]+))",RegexOptions.CultureInvariant,limit);
        foreach(Match m in tags.Matches(html)){
            if(!m.Value.StartsWith("<a",StringComparison.OrdinalIgnoreCase))continue;
            var h=href.Match(m.Value);if(!h.Success)continue;
            string raw=WebUtility.HtmlDecode(h.Groups[1].Value+h.Groups[2].Value+h.Groups[3].Value);
            Uri url;
            if(raw.Contains("\\")||raw.Any(Char.IsControl)||!Uri.TryCreate(page,raw,out url))continue;
            url=DirectLink.Parse(url.AbsoluteUri);
            if(url==null||!Regex.IsMatch(url.AbsolutePath,@"(?i)(?:\.(exe|msi|msix|msixbundle|appx|appxbundle|zip|msu|7z|apk|ipa)|/download/?)$"))continue;
            if(url.AbsoluteUri!=page.AbsoluteUri&&seen.Add(url.AbsoluteUri))links.Add(url);
            if(links.Count>=80)break;
        }
        return links.OrderByDescending(x=>Regex.IsMatch(x.AbsolutePath,@"(?i)\.(exe|msi|msix|msixbundle)$"))
            .ThenByDescending(x=>x.IdnHost==page.IdnHost).Take(30).ToList();
    }
    internal static PageLinks Read(Uri uri,HttpWebResponse response,CancellationToken ct){
        var buf=new byte[1024*1024];int pos=0,n;
        using(var input=response.GetResponseStream()){
            while(pos<buf.Length&&(n=input.Read(buf,pos,Math.Min(32768,buf.Length-pos)))>0){
                ct.ThrowIfCancellationRequested();pos+=n;
            }
        }
        string charset=response.CharacterSet??"";
        if(!Regex.IsMatch(response.ContentType??"","charset",RegexOptions.IgnoreCase))
            charset=Regex.Match(Encoding.ASCII.GetString(buf,0,Math.Min(4096,pos)),@"(?i)charset\s*=\s*['""]?([a-z0-9_-]+)").Groups[1].Value;
        var encoding=Regex.IsMatch(charset,@"(?i)\A(gbk|gb2312|gb18030)\z")?Encoding.GetEncoding(54936):Encoding.UTF8;
        return new PageLinks(uri,encoding.GetString(buf,0,pos));
    }
}
public partial class Shell {
    internal static string FromBrowser(string text){
        const string tag="#packfinder-send";
        if(text==null||!text.EndsWith(tag,StringComparison.Ordinal))return null;
        var u=DirectLink.Parse(text.Substring(0,text.Length-tag.Length));
        return u==null?null:u.AbsoluteUri;
    }
    void PasteBrowser(){
        try{
            string text=Clipboard.GetText();
            if(DirectLink.Parse(text)==null){MessageBox.Show(Win,"请用寻包扩展发送链接，或复制网页/安装包的 HTTPS 地址。","寻包");return;}
            DirectDialog(FromBrowser(text)??text);
        }catch(System.Runtime.InteropServices.COMException){MessageBox.Show(Win,"剪贴板正忙，请重试。","寻包");}
    }
}
}
