using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace PackFinder {
internal sealed class DirectLink {
    internal Uri Original,Final;
    internal string Name,Tag;
    internal long Size;
    internal bool Ranges,Proxied;
    internal static bool LooksLike(string input){
        return Regex.IsMatch(input??"", @"(?i)^\s*(?:[a-z][a-z0-9+.-]+://|https?:|ftp:|//)");
    }
    internal static Uri Parse(string raw){
        Uri u;
        if(String.IsNullOrWhiteSpace(raw)||raw.Length>8192||raw.Any(Char.IsControl)||raw.Contains("\\")||
           !raw.StartsWith("https://",StringComparison.OrdinalIgnoreCase)||!Uri.TryCreate(raw,UriKind.Absolute,out u)||
           u.HostNameType!=UriHostNameType.Dns||!u.IsDefaultPort||u.UserInfo!=""||u.IsLoopback||
           !u.IdnHost.Contains(".")||u.IdnHost.EndsWith(".")||u.IdnHost.EndsWith(".local",StringComparison.OrdinalIgnoreCase))return null;
        return new Uri(u.GetLeftPart(UriPartial.Query));
    }
    internal static bool Public(IPAddress ip){
        if(IPAddress.IsLoopback(ip))return false;
        if(ip.IsIPv4MappedToIPv6)return Public(ip.MapToIPv4());
        var b=ip.GetAddressBytes();
        if(b.Length==16)return (b[0]&224)==32;
        return !(b[0]==0||b[0]==10||b[0]==127||b[0]>=224||
            b[0]==169&&b[1]==254||b[0]==172&&b[1]>=16&&b[1]<=31||
            b[0]==192&&b[1]==168||b[0]==100&&b[1]>=64&&b[1]<=127||
            b[0]==198&&(b[1]==18||b[1]==19));
    }
    static bool Synthetic(IPAddress ip){
        var b=ip.GetAddressBytes();
        return b.Length==4?b[0]==198&&(b[1]==18||b[1]==19):
            b[0]==32&&b[1]==1&&b[2]==0&&b[3]==2&&b[4]==0&&b[5]==0;
    }
    internal static bool CheckHost(Uri u,HttpWebRequest req){
        var ips=Dns.GetHostAddresses(u.IdnHost);
        if(ips.Length>0&&ips.All(ip=>Public(ip)&&!Synthetic(ip)))return false;
        var proxy=WebRequest.DefaultWebProxy;
        if(ips.Length>0&&ips.All(Synthetic)&&proxy!=null&&!proxy.IsBypassed(u)){
            var endpoint=proxy.GetProxy(u);
            if(endpoint!=null&&endpoint!=u&&endpoint.Scheme=="http"){
                req.Proxy=new WebProxy(endpoint,false);
                return true;
            }
        }
        // Transparent TUN clients can return a matching benchmark IPv4/IPv6 pair without a system proxy.
        // Only accept the paired representation for a DNS name. Keep platform TLS hostname validation.
        if(ips.Length==2&&ips.All(Synthetic)){
            var v4=ips.FirstOrDefault(x=>x.GetAddressBytes().Length==4);
            var v6=ips.FirstOrDefault(x=>x.GetAddressBytes().Length==16);
            if(v4!=null&&v6!=null){
                byte[] a=v4.GetAddressBytes(),b=v6.GetAddressBytes();
                int n=((a[1]-18)*65536+a[2]*256+a[3]);
                // Synthetic v4/v6 counters may drift independently. Restrict this exception to exact catalog hosts.
                if((u.IdnHost=="www.netacad.com"||u.IdnHost=="nodejs.org"||OfficialFile(u))&&b.Skip(4).Take(9).All(x=>x==0))return true;
                if(b.Skip(4).Take(9).All(x=>x==0)&&n>0&&b[13]*65536+b[14]*256+b[15]==n-1)return true;
            }
        }
        throw new InvalidDataException("仅支持公网域名。若使用虚拟 DNS，请检查系统代理配置。");
    }
    internal static bool OfficialFile(Uri u){
        if(u==null||u.Scheme!="https"||!u.IsDefaultPort||u.UserInfo!=""||u.Query!="")return false;
        string path=u.AbsolutePath;
        return (u.IdnHost=="nodejs.org"&&Regex.IsMatch(path,@"\A/dist/v(\d+\.\d+\.\d+)/node-v\1-(x64|arm64|x86)\.msi\z"))||
            (u.IdnHost=="www.python.org"&&Regex.IsMatch(path,@"\A/ftp/python/(\d+\.\d+\.\d+)/python-\1(-amd64|-arm64)?\.exe\z"))||
            (u.IdnHost=="go.dev"&&Regex.IsMatch(path,@"\A/dl/go\d+\.\d+(\.\d+)?\.windows-(amd64|arm64|386)\.msi\z"));
    }
    internal static string Label(Uri u){
        var p=Product.All.FirstOrDefault(x=>x.HasWebsite&&new Uri(x.Home).IdnHost==u.IdnHost);
        return u.IdnHost+(p==null?"  ·  未核实的域名":"  ·  匹配 "+p.Name+" 官网域名，文件待验真");
    }
    internal static string FileName(Uri uri,string disposition){
        string name=Uri.UnescapeDataString(uri.Segments.Last());
        System.Net.Http.Headers.ContentDispositionHeaderValue header;
        if(System.Net.Http.Headers.ContentDispositionHeaderValue.TryParse(disposition,out header)){
            string h=header.FileNameStar??header.FileName;
            if(!String.IsNullOrWhiteSpace(h))name=h.Trim('"');
        }
        if(name.Length>170||!Regex.IsMatch(name,@"(?i)\A[\p{L}\p{N}_][\p{L}\p{N}._+() -]*\.(exe|msi|msix|msixbundle|appx|appxbundle|zip|msu|7z|apk|ipa)\z"))
            throw new InvalidDataException("没有识别到安装包文件名。请复制官网中下载按钮的实际文件链接。");
        return name;
    }
    internal static void ValidateBody(HttpWebResponse r){
        if(Regex.IsMatch(r.ContentType??"",@"(?i)^(text/|application/(json|xml|xhtml))")||
           (!String.IsNullOrEmpty(r.ContentEncoding)&&r.ContentEncoding!="identity"))
            throw new InvalidDataException("该链接返回网页、登录提示或不支持的内容，请在浏览器中取得安装包直链。");
    }
    internal static DirectLink Probe(Uri start,Func<Uri,bool> approve,CancellationToken ct){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        Uri u=start;bool range=true;
        for(int i=0;i<10;i++){
            ct.ThrowIfCancellationRequested();
            var req=(HttpWebRequest)WebRequest.Create(u);
            bool proxied=CheckHost(u,req);
            req.Timeout=15000;req.ReadWriteTimeout=15000;req.AllowAutoRedirect=false;
            req.Headers["Accept-Encoding"]="identity";req.UserAgent="PackFinder/1.1 (Windows)";
            if(range)req.AddRange(0,0);
            using(ct.Register(()=>req.Abort())){
                HttpWebResponse r;
                try{r=(HttpWebResponse)req.GetResponse();}
                catch(WebException ex){
                    using(var err=ex.Response as HttpWebResponse){
                        if(err!=null&&((int)err.StatusCode==401||(int)err.StatusCode==403))throw new PageLinks(u,""){Denied=(int)err.StatusCode};
                        if(range&&err!=null&&((int)err.StatusCode==416||(int)err.StatusCode==400)){range=false;continue;}
                        throw new InvalidDataException(err==null?"连接失败，请检查网络。":"服务器返回 HTTP "+(int)err.StatusCode+"，请核对链接有效期及登录要求。");
                    }
                }
                using(r){
                    int code=(int)r.StatusCode;
                    if(code>=300&&code<400){
                        Uri next;string loc=r.Headers["Location"];
                        if(String.IsNullOrWhiteSpace(loc)||!Uri.TryCreate(u,loc,out next)||(next=Parse(next.AbsoluteUri))==null)
                            throw new InvalidDataException("跳转地址不安全，已停止。");
                        if(next.IdnHost!=u.IdnHost&&!approve(next))throw new OperationCanceledException();
                        u=next;continue;
                    }
                    if(Regex.IsMatch(r.ContentType??"",@"(?i)^(text/html|application/xhtml)")||PageLinks.Cisco(u)&&Regex.IsMatch(r.ContentType??"",@"(?i)^(text/|application/json)")){
                        if(range&&code==206){range=false;continue;}
                        throw PageLinks.Read(u,r,ct);
                    }
                    ValidateBody(r);
                    long size=r.ContentLength;
                    if(code==206){
                        var m=Regex.Match(r.Headers["Content-Range"]??"",@"(?i)^bytes 0-0/([0-9]+)$");
                        if(!range||!m.Success||!long.TryParse(m.Groups[1].Value,out size))throw new InvalidDataException("分段响应异常。");
                    }else if(code!=200)throw new InvalidDataException("未取得完整文件信息。");
                    if(size<=0)throw new InvalidDataException("未能确认文件大小，请换用可核对长度的直链。");
                    string tag=r.Headers["ETag"];
                    return new DirectLink{Original=start,Final=u,Proxied=proxied,Name=FileName(u,r.Headers["Content-Disposition"]),Size=size,Ranges=code==206,
                        Tag=Regex.IsMatch(tag??"","^\"[^\"\\r\\n]+\"$")?tag:null};
                }
            }
        }
        throw new InvalidDataException("重定向次数过多。");
    }
    internal string Key(string hash){
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(Final.AbsoluteUri+"\n"+Tag+"\n"+Size+"\n"+hash))).Replace("-","");
    }
    internal Entry Package(string hash){
        return new Entry{Direct=this,Name=Name,Version="",Target="直链-"+Final.IdnHost,Source="用户直链",Risk=true,
            Url=Final.AbsoluteUri,Hash=hash,Bytes=Size,Type="在线"};
    }
}
public partial class Shell {
    internal string DirectSaveFolder=Engine.Downloads;
    internal void DirectDialog(string raw,bool extension=false){
        Uri uri=DirectLink.Parse(raw);
        if(uri==null||!Online){
            MessageBox.Show(Win,!Online?"联网搜索已关闭，未访问该链接。":"请粘贴标准 HTTPS 公网直链。不支持账号密码、IP 地址或非标准端口。","寻包");return;
        }
        var w=new Window{Owner=Win,Title="寻包 · 官网与直链下载",Width=558,MaxHeight=SystemParameters.WorkArea.Height-20,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,FontFamily=Win.FontFamily};
        var box=new StackPanel{Margin=new Thickness(24)};w.Content=new ScrollViewer{Content=box,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Func<string,int,string,TextBlock> line=(s,n,c)=>{
            var t=new TextBlock{Text=s,FontSize=n,Foreground=Ink(c),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
            box.Children.Add(t);return t;
        };
        var heading=line(extension?"正在解析扩展链接":"核对下载来源",21,"#172943");
        var pasted=line((extension?"扩展传入    ":"粘贴来源    ")+DirectLink.Label(uri),13,"#203856");
        var result=line("若为网页将列出候选文件，直链将直接保存。跨域跳转会再次询问。",13,"#455E80");
        var warning=line("风险提示    HTTPS 只保护连接，不能证明安装包安全。"+(uri.Query!=""?" 此链接含参数，可能包含临时凭据，请勿分享。":""),13,"#9B510E");
        var probing=new ProgressBar{Height=10,IsIndeterminate=true,Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,12)};
        box.Children.Add(probing);
        var candidates=new ComboBox{Margin=new Thickness(0,2,0,12),MinHeight=34,MaxDropDownHeight=260,Visibility=Visibility.Collapsed};
        box.Children.Add(candidates);
        var reference=line("参考 SHA-256（可选，建议从官网独立获取）",13,"#203856");

        var hash=new TextBox{FontSize=13,Padding=new Thickness(6),Margin=new Thickness(0,0,0,12)};box.Children.Add(hash);
        var auto=new CheckBox{Content="检测到直链后自动下载到「下载」目录，不运行文件",IsChecked=true,Margin=new Thickness(0,0,0,10)};
        box.Children.Add(auto);
        var note=line("",13,"#9B510E");
        var go=new Button{Content="确认来源，解析并下载",Style=(Style)Win.FindResource("Primary"),Height=38};box.Children.Add(go);
        DirectLink link=null;
        Uri target=uri,browser=uri;
        bool followed=false,inspectFile=false,waiting=false;
        auto.Checked+=(s,e)=>{if(link==null&&!waiting)go.Content="确认来源，解析并下载";};
        auto.Unchecked+=(s,e)=>{if(link==null&&!waiting)go.Content="仅解析并检测";};
        var extra=new WrapPanel{Margin=new Thickness(0,10,0,0)};box.Children.Add(extra);
        Action<string,Action> secondary=(title,action)=>{
            var btn=Btn(title,action);btn.Style=(Style)Win.FindResource(typeof(Button));btn.Margin=new Thickness(0,4,6,0);extra.Children.Add(btn);
        };
        secondary("浏览器打开",()=>OpenSite(browser.AbsoluteUri));

        Button receiveButton=null;
        receiveLink=incoming=>{
            if(!w.IsVisible||!go.IsEnabled)return;
            extra.Children[0].Visibility=Visibility.Visible;followed=false;extension=true;heading.Text="正在解析扩展链接";waiting=false;extra.Children[2].Visibility=receiveButton.Visibility=Visibility.Visible;target=uri=DirectLink.Parse(incoming);browser=target;link=null;
            if(target==null)return;
            candidates.Visibility=Visibility.Collapsed;
            reference.Visibility=hash.Visibility=auto.Visibility=Visibility.Visible;
            hash.Clear();go.Content=auto.IsChecked==true?"确认来源，解析并下载":"仅解析并检测";
            pasted.Text="扩展传入    "+DirectLink.Label(target);result.Text="请核对域名，临时链接请勿分享。";
            note.Text="";w.Activate();go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        Action paste=()=>{
            string incoming=FromBrowser(Clipboard.GetText());
            if(incoming==null){note.Text="请右键真实下载链接，选择「使用寻包下载此链接」。也可用扩展复制后再接收。";return;}
            receiveLink(incoming);
        };
        secondary("从剪贴板接收",paste);
        receiveButton=(Button)extra.Children[1];
        secondary("已下载，选文件验真",()=>{inspectFile=true;w.Close();});
        var cancelProbe=new CancellationTokenSource();
        Entry chosen=null;
        Action update=()=>{
            if(link==null)return;
            bool has=VerificationPolicy.NormalizeSha256(hash.Text.Trim())!=null;
            note.Text=(link.Ranges&&(has||link.Tag!=null)?"支持分段，可选 4 / 8 / 16 路。":"缺少分段支持或稳定的文件标识，将单连接下载。")+
                (has?"下载后须与输入值一致。":"无参考值，只能计算摘要，无法确认文件来源。");
            go.Content=has?"核对来源后下载":"了解风险，仍要下载";
        };
        hash.TextChanged+=(s,e)=>update();
        w.Closed+=(s,e)=>cancelProbe.Cancel();
        go.Click+=async(s,e)=>{
            if(waiting){if(PageLinks.PacketTracer(browser)){OpenSite(PageLinks.CiscoDownloads);return;}inspectFile=true;w.Close();return;}
            if(hash.Text.Trim()!=""&&VerificationPolicy.NormalizeSha256(hash.Text.Trim())==null){note.Text="请输入完整的 64 位 SHA-256，或清空参考值。";return;}
            if(link!=null){
                string h=VerificationPolicy.NormalizeSha256(hash.Text.Trim());
                if(h==null&&hash.Text.Trim()!=""){note.Text="请输入 64 位十六进制摘要，或清空参考值。";return;}
                chosen=link.Package(h);w.Close();return;
            }
            if(candidates.Visibility==Visibility.Visible){
                var selected=candidates.SelectedItem as ComboBoxItem;
                if(selected==null)return;
                target=(Uri)selected.Tag;
                if(target.IdnHost!=browser.IdnHost&&MessageBox.Show(w,"即将访问不同的下载域名，文件来源尚未确认。\n\n"+DirectLink.Label(target),"核对下载来源",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            }
            warning.Text="HTTPS 仅保护连接，文件仍需验真。"+(target.Query==""?"":"含临时参数，请勿分享。");
            probing.Visibility=Visibility.Visible;receiving=true;go.IsEnabled=extra.IsEnabled=candidates.IsEnabled=hash.IsEnabled=auto.IsEnabled=false;go.Content="正在检测…";note.Text="";
            try{
                link=await Task.Run(()=>DirectLink.Probe(target,next=>w.Dispatcher.Invoke(new Func<bool>(()=>w.IsVisible&&MessageBox.Show(w,
                    "即将访问新的下载域名\n\n"+DirectLink.Label(next)+"\n\n是否允许继续？启用自动下载时会直接保存文件。","确认跨域跳转",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)==MessageBoxResult.OK)),cancelProbe.Token));
                candidates.Visibility=Visibility.Collapsed;reference.Visibility=hash.Visibility=Visibility.Visible;
                result.Text="最终来源    "+DirectLink.Label(link.Final)+(link.Proxied?"（虚拟 DNS，目标地址待核实）":"")+"\n\n"+link.Name+"    ·    "+link.Size.ToString("N0")+" 字节";
                if(!w.IsVisible)return;
                if(extension&&(!DirectLink.OfficialFile(link.Original)||!DirectLink.OfficialFile(link.Final)||link.Original!=link.Final||link.Final.Segments.Last()!=link.Name)){
                    heading.Text="请核对文件来源";auto.Visibility=Visibility.Collapsed;update();return;
                }
                if(auto.IsChecked==true){chosen=link.Package(VerificationPolicy.NormalizeSha256(hash.Text.Trim()));w.Close();return;}
                update();
            }catch(PageLinks page){
                browser=page.Page;candidates.Items.Clear();heading.Text="选择安装包";
                result.Text=browser.IdnHost==uri.IdnHost?"这是网页，未直接返回安装包。":"跳转后网页    "+DirectLink.Label(browser);
                if(extension&&page.Links.Count==1&&page.Links[0].IdnHost==browser.IdnHost&&DirectLink.OfficialFile(page.Links[0])&&target!=page.Links[0]&&!followed){
                    followed=true;target=page.Links[0];candidates.Visibility=Visibility.Collapsed;
                    Action follow=()=>{if(w.IsVisible)go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
                    System.Windows.Threading.DispatcherOperation queued=w.Dispatcher.InvokeAsync(follow);
                }else if(page.Links.Count==0){
                    candidates.Visibility=Visibility.Collapsed;
                    if(page.Denied!=0)result.Text="HTTP "+page.Denied+" · 访问受限，可能需要登录、授权或刷新过期链接。";
                    note.Text=PageLinks.Advice(browser);
                    heading.Text="请在浏览器完成下载";
                    reference.Visibility=hash.Visibility=auto.Visibility=extra.Children[2].Visibility=Visibility.Collapsed;
                    waiting=true;go.Content="选择已下载的文件验真";
                    if(PageLinks.PacketTracer(browser)){
                        heading.Text="前往 Cisco 获取安装包";
                        go.Content="打开 Cisco 官方下载中心";
                        extra.Children[0].Visibility=Visibility.Collapsed;
                        extra.Children[2].Visibility=Visibility.Visible;
                    }
                }else{
                    note.Text="发现 "+page.Links.Count+" 条候选链接。请核对系统、架构和域名，第三方文件可能被替换。";
                    foreach(var url in page.Links){
                        string name=url.Segments.Last().TrimEnd('/');
                        if(name.Length>48)name=name.Substring(0,26)+"…"+name.Substring(name.Length-18);
                        candidates.Items.Add(new ComboBoxItem{Tag=url,Content=(url.IdnHost==browser.IdnHost?"同域":"跨域 · 待核实")+"   "+url.IdnHost+"   /   "+name+(url.Query==""?"":"  [含参数]")});
                    }
                    candidates.SelectedIndex=0;candidates.Visibility=Visibility.Visible;go.Content=auto.IsChecked==true?"确认来源，下载所选文件":"检测所选文件";
                }
            }catch(OperationCanceledException){result.Text="已取消检测。";}
            catch(InvalidDataException ex){result.Text=ex.Message;note.Text="也可在浏览器继续下载，然后选回文件验真。";}
            catch(Exception){result.Text="链接检测失败，请核对网络及文件地址。";}
            finally{probing.Visibility=Visibility.Collapsed;receiving=false;extra.IsEnabled=candidates.IsEnabled=go.IsEnabled=hash.IsEnabled=auto.IsEnabled=true;if((string)go.Content=="正在检测…"){heading.Text="未能取得安装包";go.Content="重新检测";}}
        };
        bool sent=false;
        if(extension)w.ContentRendered+=(s,e)=>{if(sent)return;sent=true;if(w.IsVisible)go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
        try{w.ShowDialog();}finally{receiveLink=null;receiving=false;}
        if(inspectFile)ChoosePackage();else if(chosen!=null)Download(chosen,auto.IsChecked==true?DirectSaveFolder:null);
    }
}
}
