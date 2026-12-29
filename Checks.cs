using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using PackFinder;
namespace PackFinder {
    public partial class Shell {
        internal void ExampleResults(Entry[] items){
            Input.Text="微信";Begin(new Intent(Input.Text));
            online.AddRange(items);Refresh();Results.SelectedIndex=0;
        }
        internal bool HasHistoryRows(){
            return detail.Children.OfType<TextBlock>().Any(t=>t.Text.StartsWith("版本记录   "));
        }
        internal Button FindToggle(string prefix){
            return detail.Children.OfType<Button>().Single(b=>b.Content.ToString().StartsWith(prefix));
        }
    }
}
class Checks {
    static void Check(bool ok,string label){Console.WriteLine((ok?"PASS ":"FAIL ")+label);if(!ok)throw new Exception(label);}
    static void Snap(Shell shell,string file){Snap(shell.Win,file);}
    static void Snap(Window view,string file){
        var g=(FrameworkElement)view.Content;
        if(view.IsVisible){
            view.UpdateLayout();var bitmap2=new RenderTargetBitmap((int)Math.Ceiling(g.ActualWidth+g.Margin.Left+g.Margin.Right),(int)Math.Ceiling(g.ActualHeight+g.Margin.Top+g.Margin.Bottom),96,96,PixelFormats.Pbgra32);
            bitmap2.Render(view);var enc2=new PngBitmapEncoder();enc2.Frames.Add(BitmapFrame.Create(bitmap2));
            using(var output=File.Create(file+".png"))enc2.Save(output);return;
        }
        var size=new Size(1000,690);
        g.Measure(size);g.Arrange(new Rect(size));g.UpdateLayout();
        var bitmap=new RenderTargetBitmap(1000,690,96,96,PixelFormats.Pbgra32);
        var dv=new DrawingVisual();
        using(var d=dv.RenderOpen()){d.DrawRectangle(view.Background,null,new Rect(size));d.DrawRectangle(new VisualBrush(g){Stretch=Stretch.Fill},null,new Rect(g.Margin.Left,g.Margin.Top,g.ActualWidth,g.ActualHeight));}
        bitmap.Render(dv);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
        using(var output=File.Create(file+".png"))enc.Save(output);
    }
    static void Pump(int ms){
        var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
    }
    static void CheckView(Shell shell){
        byte[] sample=new byte[1024*1024*12];new Random(3).NextBytes(sample);
        string hash;
        using(var sha=System.Security.Cryptography.SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(sample)).Replace("-","");
        var e=new Entry{Name="示例软件",Version="1.2.3",Target="Example.App",OfflineAllowed=true,Hash=hash,Url="https://example.invalid/test.msi"};
        string parent=Path.Combine(Path.GetFullPath("transfer-tests"),Guid.NewGuid().ToString("N").Substring(0,7));
        var dialog=new DownloadView(shell.Win,e,parent,x=>{},()=>{});
        dialog.View.WindowStartupLocation=WindowStartupLocation.Manual;dialog.View.Left=-5500;dialog.View.Top=-5500;
        dialog.View.ShowInTaskbar=false;dialog.View.ShowActivated=false;
        int hold=1;
        dialog.Job.Source=(a,b,c)=>{
            if(a>0&&Volatile.Read(ref hold)==1){c.WaitHandle.WaitOne(10000);c.ThrowIfCancellationRequested();}
            return new Transfer.Reply{Partial=true,Begin=a,End=b,Size=sample.Length,Data=new MemoryStream(sample,(int)a,(int)(b-a+1),false)};
        };
        dialog.Show();dialog.Start();
        for(int i=0;i<100&&Interlocked.Read(ref dialog.Job.Received)==0;i++)Pump(50);
        dialog.Update();Snap(dialog.View,"transfer");
        var buttons=((StackPanel)((StackPanel)dialog.View.Content).Children.OfType<StackPanel>().Last()).Children;
        var primary=buttons.OfType<Button>().Single(b=>b.Content.ToString()=="暂停");
        var adaptive=((StackPanel)dialog.View.Content).Children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<CheckBox>()).Single();
        Check(((StackPanel)((FrameworkElement)buttons[0]).Parent).DesiredSize.Width<=dialog.View.ActualWidth-46,"download actions fit window");
        Check(buttons.OfType<Button>().Any(b=>b.Content.ToString()=="外部下载器"),"external downloader button present");
        Check(!adaptive.IsEnabled&&buttons.OfType<Button>().Any(b=>b.Content.ToString()=="复制下载链接"),"download controls");
        var concurrency=((StackPanel)dialog.View.Content).Children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<ComboBox>()).Single();
        Check(dialog.SelectedConcurrency()==4&&!concurrency.IsEnabled,"default 4 concurrency locked while running");
        primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i=0;i<80&&dialog.Running;i++)Pump(50);
        Check(!dialog.Running&&primary.Content.ToString()=="继续下载","pause button");Snap(dialog.View,"paused");
        Check(adaptive.IsEnabled&&concurrency.IsEnabled,"allow switching after pause");
        concurrency.SelectedIndex=2;
        Check(dialog.SelectedConcurrency()==16&&dialog.Job.IsExperimentalConcurrency,"16 concurrency marked experimental");
        concurrency.SelectedIndex=1;
        Check(dialog.SelectedConcurrency()==8&&!dialog.Job.IsExperimentalConcurrency,"8 concurrency selectable");
        adaptive.IsChecked=false;
        Check(!concurrency.IsEnabled,"concurrency disabled when adaptive off");
        Volatile.Write(ref hold,0);primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i=0;i<200&&dialog.Running;i++)Pump(50);
        Console.WriteLine("resume bytes="+dialog.Job.Resumed+" complete="+dialog.Complete+" label="+primary.Content);
        if(!dialog.Complete){
            Snap(dialog.View,"resume-error");
            foreach(TextBlock l in ((StackPanel)dialog.View.Content).Children.OfType<TextBlock>())Console.WriteLine(l.Text);
        }
        Check(!dialog.Job.Adaptive&&dialog.Complete&&dialog.Job.Resumed>0&&primary.Content.ToString()=="定位安装包","resume and locate button");
        Snap(dialog.View,"complete");dialog.View.Close();
    }
    static void Lookup(string apk){
        var tmp=Directory.CreateDirectory(Path.Combine("lookup-tests",Guid.NewGuid().ToString("N"))).FullName;
        var ct=CancellationToken.None;
        Func<string,Entry[]> search=term=>{
            string message;
            return Engine.Scan(new Query(term),2,tmp,ct,rows=>{},out message).ToArray();
        };
        foreach(var relative in new[]{@"WeChat\安装包\4.0\x64\setup.exe",@"微信电脑版\2026\win\release\install.exe",
            @"微信\win\uninstall.exe",@"微信\readme.exe",@"Other\win\setup.exe",@"Other\win\install.exe",
            @"xwechat_files\account\msg\file\2026\setup.exe",@"Tencent Files\123\FileRecv\install.exe",
            @"QQ\store\4\base1.apk",@"QQ\store\5\BASE1.APK",@"Other\win\broken.apk",@"Other\win\setup.exe.part"}){
            string path=Path.Combine(tmp,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,"Incomplete file");
        }
        var meta=Path.Combine(tmp,"Tencentsetup.exe");
        File.Copy(typeof(Checks).Assembly.Location,meta);
        Check(search("腾讯").Any(x=>x.Target==meta)&&search("tencentsetup.exe").Single().Target==meta,"Tencent filename and vendor alias");
        Check(search("寻包").Single().Target==meta&&search("PackFinder").Single().Note.Contains("文件信息"),"renamed PE product, no filename match");
        var wechat=search("微信");
        Check(wechat.Length==2&&wechat.All(x=>x.Guess&&x.Note.Contains("上级目录")),"multiple ancestors, no uninstall, sibling or vendor-only guesses");
        Check(search("Weixin").Length==2&&search("install.exe").Length==3,"alias, generic file and same names in different paths");
        Check(search("腾讯").Length==1,"messaging download folders do not imply publisher");
        File.WriteAllText(meta,"ordinary setup");
        Check(search("寻包").Length==0,"replaced file invalidates metadata");
        Check(search("QQ").Length==2&&search("base1.apk").Length==2,"directory fallback for APK, duplicate names");
        Check(search("broken.apk").Length==1&&search("no-such-app").Length==0,"bad package still matches by name");
        string label;
        Check(Engine.Scan(new Query("微信"),2,Path.Combine(tmp,"WeChat"),ct,r=>{},out label).Count==1,"selected directory itself included");
        var source=new CancellationTokenSource();source.Cancel();
        try{Engine.Scan(new Query("微信"),2,tmp,source.Token,r=>{},out label);throw new Exception("scan ignored cancellation");}
        catch(OperationCanceledException){Check(true,"cancelled search");}
        if(apk!=null){
            string path=Path.Combine(tmp,"base1.apk");
            File.Copy(apk,path);
            var r=search("cn.packfinder.packfinder").Single();
            Check(r.Target==path&&r.Note.Contains("寻包")&&r.Version!=""&&search("寻包").Any(x=>x.Target==path),"renamed real APK by id and app label");
        }
    }
    static Entry Package(string id,string v){
        return new Entry{Type="在线",Name="微信",Target=id,Version=v,Key="p:"+id+"|"+v};
    }
    static void Timed(){
        var p=new Intent("微信");var t=CancellationToken.None;string message;
        var tests=new System.Collections.Generic.Dictionary<string,Func<int>>{
            {"scan",()=>Engine.Scan(p.Query,0,null,t,b=>{},out message).Count},
            {"registry",()=>Engine.Installed(p.Query,t).Count},
            {"winget search",()=>Engine.Packages(p.Query,false,t).Count},
            {"winget list",()=>Engine.Packages(p.Query,true,t).Count},
            {"new versions",()=>Sources.Versions(Package("Tencent.WeChat.Universal",""),t).Count},
            {"legacy versions",()=>Sources.Versions(Package("Tencent.WeChat",""),t).Count},
            {"archive",()=>Sources.Archive(p,t).Count},
            {"web",()=>Sources.Search(p,"历史版本 下载",t).Count}
        };
        var watch=System.Diagnostics.Stopwatch.StartNew();
        System.Threading.Tasks.Parallel.ForEach(tests,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=10},pair=>{
            var w=System.Diagnostics.Stopwatch.StartNew();string result;
            try{result=pair.Value().ToString();}catch(Exception ex){result=ex.Message;}
            Console.WriteLine(pair.Key+" "+result+" ran "+w.ElapsedMilliseconds+" ms - ready "+watch.ElapsedMilliseconds+" ms");
        });
    }
    static void V2(){
        foreach(string s in new[]{"红色警戒2","红色警戒 2","红警2","Red Alert 2","RA2"}){
            var game=new Intent(s);
            Check(game.Version==""&&game.Query.Match("红警2安装包.zip")&&game.Query.Match("Red Alert 2 Setup.exe")&&game.Query.Match("RA2.exe")&&!game.Query.Match("红色警戒3.exe"),"title number and aliases "+s);
        }
        var q=new Intent("微信 3.9");
        foreach(var phrase in new[]{"packet tracer","PacketTracer","Cisco Packet Tracer","思科模拟器","packet tracer 官网下载"}){
            var pt=new Intent(phrase);
            var pages=Sources.DirectoryPages(pt);
            pages.Add(new Entry{Type="在线",Name="官网",Source="第三方网站",Page="https://www.netacad.com.example.org",Risk=true,Version="99.0"});
            var cisco=AppGroup.Build(pages,pt).First();
            Check(cisco.Website!=null&&cisco.Website.Page==PageLinks.CiscoDownloads&&cisco.Recommended==null,"official Cisco page "+phrase);
        }
        Check(!new Intent("PackFinder").Known.HasWebsite,"GitHub project separate from vendor website");
        Check(Sources.DirectoryPages(new Intent("Packet Tracer Pro")).Count==0,"no partial website match");
        Check(q.Version=="3.9"&&q.Query.Online=="WeChat"&&q.History,"specified version");
        Check(new Intent("下载过的微信安装包").Local&&new Intent("已安装的微信").Installed,"offline intents");
        Check(new Intent("微信安卓版 8.0").Platform=="Android"&&new Intent("iOS 微信 8.0.7").Name=="微信","platform intent");
        Check(new Intent("7-Zip").Version==""&&new Intent("Office 365").Name=="Office 365"&&new Intent("Windows Terminal").Name=="Windows Terminal","product numbers");
        Check(new Intent("base1.apk").Local&&new Intent(@"C:\Downloads\腾讯\setup.exe").Name=="setup.exe","path never sent");
        Check(Releases.Matches("v3.9.12","3.9")&&!Releases.Matches("3.90","3.9"),"version boundaries");
        var stable=Package("Tencent.WeChat.Universal","4.10.1");
        var old=Package("Tencent.WeChat","3.9.12.58");
        var risk=new Entry{Type="在线",Name="微信",Key="web",Target="mirror.invalid",Source="网盘分享",Version="98.0",Risk=true};
        var local=new Entry{Type="本地",Name="setup.exe",Key="local",Target=@"C:\微信\setup.exe",Product="微信",Version="3.9.12.58"};
        var weak=new Entry{Type="本地",Name="install.exe",Key="folder",Target=@"C:\微信\install.exe",Version="99.0",FolderOnly=true};
        var diff=new Entry{Type="本地",Name="base1.apk",Key="apk",Target="base1.apk",Product="微信",Package="com.example.other",Version="23.1"};
        var list=new[]{Package("Tencent.WeChat.Universal","4.9.12"),Package("Tencent.WeChat.Universal","5.0-beta"),stable,old,risk,local,weak,
            Package("Other.WeChat","99.99"),diff};
        var groups=AppGroup.Build(list,q);var app=groups.First();
        Check(groups.Count==3&&app.Items.Count==7,"conflicting package IDs separated");
        Check(app.Latest.Version=="4.10.1"&&app.Latest.Preferred==stable,"numeric stable beats test and untrusted versions");
        Check(app.Recommended.Preferred==old&&app.Recommended.Local&&app.Recommended.Items.Count==2,"local copy and version grouped");
        Check(app.Loose.Contains(weak)&&app.Versions.All(l=>l.Version!="99.0"),"folder evidence cannot establish version");
        Check(AppGroup.Build(list,new Intent("微信 2.5")).First().Recommended==null,"no silent version substitution");
        Check(AppGroup.Build(list,new Intent("微信")).First().Recommended.Preferred==stable,"default stable");
        Check(Sources.ParseVersions("Version\n-------\n3.9.10\n3.9.1\nnot a version",old).Count==2,"winget history parser");
        Check(Sources.Safe("https://user@example.org/")==null&&Sources.Safe("https://127.0.0.1/file")==null&&Sources.Safe("javascript:alert(1)")==null,"malformed URL excluded");
        var parsed=Sources.ParseSearch("<a class='result__a' href='https://pan.baidu.com/a'>微信 3.9.1 网盘</a>"+
            "<a class='result__a' href='https://x.example.org/'>微信 6.3.1 (iOS)</a><a class='result__a' href='https://x.example.org/'>其他软件</a>",q);
        Check(parsed.Count==1&&parsed.First().Risk&&parsed.First().Channel=="网盘分享"&&parsed.First().Version=="3.9.1","direct third party, exclude incompatible platform");
        var tag=new Sources.Tag{Name="mobile-v1.0.1"};
        var assets=Sources.ParseAssets("<li><a href=\"/Qihe72/PackFinder/releases/download/mobile-v1.0.1/PackFinder-Windows-1.1.1.exe\">Windows</a><span>sha256:"+new string('a',64)+"</span></li>",new Intent("寻包"),"Qihe72/PackFinder",tag);
        Check(assets.Count==1&&assets.First().Version=="1.1.1"&&Transfer.Eligible(assets.First()),"platform asset version and SHA256");
        var self=PackageInspector.Identify(typeof(Checks).Assembly.Location);PackageInspector.Verify(self,CancellationToken.None);
        Check(self.Product=="PackFinder"&&self.Version.StartsWith("2.0")&&self.Hash.Length==64&&!self.Signature.Contains("通过"),"offline executable identification");
        var system=PackageInspector.Identify(Path.Combine(Environment.SystemDirectory,"cmd.exe"));PackageInspector.Verify(system,CancellationToken.None);
        Console.WriteLine("Local signature status "+system.Signature);
        var fixture=Path.Combine(Path.GetTempPath(),"pf-"+Guid.NewGuid().ToString("N")+".apk");
        File.WriteAllText(fixture,"corrupt");
        try{Check(PackageInspector.Identify(fixture).Guess,"corrupt APK stays unknown");}finally{File.Delete(fixture);}
    }
    static void WaitFor(Shell shell,int seconds){
        for(int i=0;i<seconds*5;i++){Pump(200);if(((Button)shell.Win.FindName("Go")).Content.ToString()=="搜索")break;}
    }
    static void Click(Shell shell,string name){
        ((Button)shell.Win.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(90);
    }
    static void WebChecks(bool live){
        var page=new Uri("https://www.netacad.com/cisco-packet-tracer");
        var html="<script>\"<a href='skip.exe'>\"</script><!--<a href='/other.msi'>--><a href='../good.msi?a=1&amp;b=2'>ok</a><a href='https://cdn.example.org/get.zip'>zip</a><a href='http://bad.example.org/file.exe'>bad</a><a href='https://evil.local/setup.exe'>local</a><a href='/good.msi?a=1&amp;b=2'>dup</a>";
        var list=PageLinks.Extract(page,html);
        Check(list.Count==2&&list[0].Query=="?a=1&b=2"&&list[1].Host=="cdn.example.org","HTML links resolved and deduplicated");
        Check(PageLinks.PacketTracer(page)&&PageLinks.PacketTracer(new Uri(PageLinks.CiscoDownloads))&&!PageLinks.PacketTracer(new Uri("https://www.netacad.com/courses"))&&!PageLinks.PacketTracer(new Uri("https://www.netacad.com.example.org/cisco-packet-tracer")),"only Packet Tracer pages offer the Cisco resource hub");
        Check(PageLinks.Advice(page).Contains("Cisco")&&!PageLinks.Cisco(new Uri("https://netacad.com.example.org")),"Cisco login help on exact domain");
        Check(Shell.FromBrowser("https://example.org/a.msi?x=1#packfinder-send")=="https://example.org/a.msi?x=1"&&Shell.FromBrowser("http://example.org/#packfinder-send")==null,"extension handoff");
        if(!live)return;
        foreach(var u in new[]{page,new Uri("https://nodejs.org/dist/v22.12.0/")}){
            try{DirectLink.Probe(u,x=>x.IdnHost==u.IdnHost,CancellationToken.None);throw new Exception("page treated as file");}
            catch(PageLinks p){
                Console.WriteLine(p.Page.IdnHost+" candidates "+p.Links.Count);
                Check(PageLinks.Cisco(u)||p.Links.Any(x=>x.AbsolutePath.EndsWith(".msi")),"live website recognized "+u.IdnHost);
            }
        }
    }
    static void BridgeTests(){
        var url="https://example.org/app.msi?tag=test";
        using(var bytes=new MemoryStream()){
            var b=Encoding.UTF8.GetBytes("{\"url\":\""+url+"\"}");
            var writer=new BinaryWriter(bytes);writer.Write(b.Length);writer.Write(b);bytes.Position=0;
            Check(Bridge.Read(bytes)==url,"native origin message decode");
        }
        var id=Guid.NewGuid().ToString("N");
        string got=null;
        using(var c=new CancellationTokenSource(9000)){
            var listen=Bridge.Listen(s=>{got=s;return true;},c.Token,id);
            try{
                Check(Bridge.Send(id,url)&&got==url,"extension message via current-user pipe");
                Check(!Bridge.Send(id,"file:///C:/test.exe"),"non-HTTPS pipe message rejected");
            }finally{c.Cancel();listen.GetAwaiter().GetResult();}
        }
    }
    static void Automatic(Shell shell,bool extension=false){
        shell.DirectSaveFolder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"auto",Guid.NewGuid().ToString("N").Substring(0,6));
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
        bool started=false;int ticks=0;
        timer.Tick+=(s,e)=>{
            var w=Application.Current.Windows.OfType<Window>().FirstOrDefault(x=>x.Owner==shell.Win);
            if(++ticks>210){timer.Stop();if(w!=null)w.Close();return;}
            if(w==null||started||extension)return;
            var panel=(StackPanel)((ScrollViewer)w.Content).Content;
            panel.Children.OfType<TextBox>().Single().Text="5fa43604523be95f8e73c4c98337a5c2bf02450a6525ad25ec2926e464e6bcef";
            started=true;panel.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        shell.Input.Text="https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi";
        timer.Start();if(extension)shell.DirectDialog(shell.Input.Text,true);else shell.Start();timer.Stop();
        Check((extension||started)&&ticks<=210,extension?"extension enters download without click":"single confirmation enters download");
        bool captured=false;
        for(int i=0;i<600;i++){
            Pump(200);
            var view=Application.Current.Windows.OfType<Window>().FirstOrDefault(x=>x.Owner==shell.Win&&x.TaskbarItemInfo!=null);
            if(!captured&&view!=null&&view.TaskbarItemInfo.ProgressValue>0.25&&view.TaskbarItemInfo.ProgressValue<0.95){
                view.UpdateLayout();Snap(view,"download-progress");captured=true;
            }
            if(Directory.Exists(shell.DirectSaveFolder)&&Directory.GetFiles(shell.DirectSaveFolder,"*.msi",SearchOption.AllDirectories).Length==1){
                if(view!=null){Pump(350);Snap(view,"download-result");}
                using(var sha=System.Security.Cryptography.SHA256.Create())
                using(var input=File.OpenRead(Directory.GetFiles(shell.DirectSaveFolder,"*.msi",SearchOption.AllDirectories).Single()))
                    Check(BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant()=="5fa43604523be95f8e73c4c98337a5c2bf02450a6525ad25ec2926e464e6bcef","automatic save of verified MSI");
                return;
            }
        }
        throw new Exception("automatic download did not finish");
    }
    static void CiscoDialog(Shell shell){
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
        bool ok=false;int ticks=0;
        timer.Tick+=(s,e)=>{
            var w=Application.Current.Windows.OfType<Window>().FirstOrDefault(x=>x.Owner==shell.Win);
            if(++ticks>180){timer.Stop();if(w!=null)w.Close();return;}
            if(w==null)return;
            var panel=(StackPanel)((ScrollViewer)w.Content).Content;
            var button=panel.Children.OfType<Button>().Single();
            if(!button.IsEnabled)return;
            ok=button.Content.ToString()=="打开 Cisco 官方下载中心"&&panel.Children.OfType<TextBlock>().Any(x=>x.Text.Contains("Cisco 网页"));
            timer.Stop();w.UpdateLayout();Snap(w,"cisco-dialog");w.Close();
        };
        shell.Input.Text="https://www.netacad.com/cisco-packet-tracer";timer.Start();shell.DirectDialog(shell.Input.Text,true);
        timer.Stop();Check(ok,"Cisco page stays in app and waits for handoff");
    }
    static void Views(Shell shell){
        shell.ExampleResults(new[]{Package("Tencent.WeChat.Universal","4.10.1"),Package("Tencent.WeChat.Universal","4.9.12")});
        Pump(150);Check(!shell.HasHistoryRows(),"history collapsed by default");Snap(shell,"p0-results");
        shell.FindToggle("其他来源与版本").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(90);
        Check(shell.HasHistoryRows(),"expand history without network");
        shell.FindToggle("收起其他来源").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(90);
        Check(!shell.HasHistoryRows(),"collapse history");Click(shell,"Home");
        Click(shell,"History");
        Check(((TextBlock)shell.Win.FindName("Welcome")).Text.Contains("版本"),"version entrance");
        Click(shell,"Home");Click(shell,"OnDevice");WaitFor(shell,12);
        Check(shell.Results.Items.Count>0&&shell.Results.Items.OfType<Entry>().All(e=>e.Type=="已装"),"local applications entrance");
        Click(shell,"Home");shell.Inspect(typeof(Checks).Assembly.Location);WaitFor(shell,10);
        Check(shell.Results.Items.OfType<Entry>().Single().Hash.Length==64,"identify entry computes SHA256");
        Snap(shell,"identify");
        shell.Inspect(typeof(Checks).Assembly.Location,new string('0',64));WaitFor(shell,10);
        Check(shell.Results.Items.OfType<Entry>().Single().RiskInfo.HashConflict,"selected external file verifies against reference");
        Click(shell,"Home");
        Check(((Grid)shell.Win.FindName("Landing")).IsVisible,"return to landing");
    }
    [STAThread] static int Main(string[] args){
        try{
            string apk=args.Length>1&&args[0]=="lookup"?Path.GetFullPath(args[1]):null;
            Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
            if(args.Length>0&&args[0]=="lookup"){Lookup(apk);return 0;}
            if(args.Length>0&&args[0]=="catalog"){
                var entry=new Entry{Target=Path.Combine(Environment.SystemDirectory,"cmd.exe"),Name="cmd.exe"};
                PackageInspector.Verify(entry,CancellationToken.None,null);
                Console.WriteLine(entry.Signature);
                Check(entry.SignatureInfo.Status==SignatureStatus.Valid,"Windows system file signature");return 0;
            }
            if(args.Length>0&&args[0]=="bridge"){BridgeTests();return 0;}
            if(args.Length>0&&args[0]=="web"){WebChecks(args.Length>1);return 0;}
            if(args.Length>0&&args[0]=="direct"){TransferTests.Direct(args.Length>1);return 0;}
            if(args.Length>0&&args[0]=="node-live"){TransferTests.NodeMirror();return 0;}
            if(args.Length>0&&args[0]=="transfer"){TransferTests.Run(args.Length>1&&args[1]=="live");return 0;}
            if(args.Length>0&&args[0]=="time"){Timed();return 0;}
            if(args.Length>0&&args[0]=="v2"){V2();return 0;}
            var token=CancellationToken.None;
            var q=new Query("微信");
            Check(q.Match("WeixinSetup.exe")&&q.Match("WeChatSetup.exe"),"aliases");
            Check(Engine.Web("file:///C:/test")==null && Engine.Web("javascript:alert(1)")==null,"web link guard");
            var tmp=Directory.CreateDirectory("Samples").FullName;
            foreach(var name in new[]{"WeChatSetup.exe","WeChatUninstall.exe","Weixin.zip","WeChat.exe","WeChat.msi","UninsWeChat.exe","ChromeSetup.exe"})File.WriteAllText(Path.Combine(tmp,name),"test data only");
            string msg;var matches=Engine.Scan(q,2,tmp,token,b=>{},out msg);
            Check(matches.Count==4&&matches.Count(x=>x.Guess)==2,"installer vs uncertain vs uninstall");
            var appDir=Directory.CreateDirectory(Path.Combine(tmp,"产品, 测试","bin")).FullName;
            var exe=Path.Combine(appDir,"ExamplePF.exe");
            File.WriteAllText(exe,"test data only");
            Check(Engine.ResolveFile("ExamplePF","\""+exe+"\",-1",tmp,token)==exe,"deep executable instead of root");
            Check(Engine.ResolveFile("ExamplePF","",Path.GetDirectoryName(appDir),token)==exe,"exact bin match");
            Check(Engine.ResolveFile("UnknownExamplePF",Path.Combine(tmp,"WeChatUninstall.exe"),tmp,token)==null,"reject uninstall target");
            Check(new Query("packfinder").Match("寻包.exe"),"portable alias");
            if(args.Length>0 && args[0]=="real"){
                if(Directory.Exists("download-test")){
                    var cached=Engine.Scan(new Query("7-Zip"),2,Path.GetFullPath("download-test"),token,b=>{},out msg);
                    Check(cached.Any(x=>x.Target.EndsWith(".msi") && x.Version=="26.06" && !x.Guess),"real downloaded MSI");
                }
                var packages=Engine.Packages(q,false,token);
                Check(packages.Any(x=>x.Target=="Tencent.WeChat.Universal")&&packages.Any(x=>x.Target=="Tencent.WeChat"),"WeChat branches "+packages.Count);
                var e=packages.First(x=>x.Target=="Tencent.WeChat.Universal");Engine.Details(e,token);
                Console.WriteLine("site="+e.Site+" url="+e.Url+" ver="+e.Version);
                Check(e.Url!=null&&e.Site!=null&&e.Hash.Length==64,"metadata");
                var installed=Engine.Packages(new Query("Edge"),true,token);
                Check(installed.Any(x=>x.Target=="Microsoft.Edge"),"Edge installed");
                var seven=Engine.Packages(new Query("7-Zip"),false,token);
                Check(seven.Any(x=>x.Target=="7zip.7zip"),"7-Zip");
                var code=Engine.Packages(new Query("VS Code"),false,token);
                Check(code.Any(x=>x.Target=="Microsoft.VisualStudioCode"),"VS Code");
                Check(Engine.Packages(new Query("noexistpkg7319847193"),false,token).Count==0,"no results");
            }
            var app=new Application();app.DispatcherUnhandledException+=(s,e)=>{Console.WriteLine("Dispatcher "+e.Exception.GetType()+" "+e.Exception.Message);Console.WriteLine(e.Exception.StackTrace);e.Handled=true;};
            var shell=new Shell();
            if(args.Length>0){
                shell.Win.WindowStartupLocation=WindowStartupLocation.Manual;shell.Win.Left=-6000;shell.Win.Top=-6000;
                shell.Win.ShowActivated=false;shell.Win.ShowInTaskbar=false;shell.Win.Show();Pump(220);
            }
            Snap(shell,"home");Console.WriteLine("Home rendered");
            if(args.Length>0&&args[0]=="automatic"){Automatic(shell,args.Length>1);app.Shutdown();return 0;}
            if(args.Length>0&&args[0]=="cisco-dialog"){CiscoDialog(shell);app.Shutdown();return 0;}
            if(args.Length>0&&args[0]=="views"){Views(shell);app.Shutdown();return 0;}
            if(args.Length>0)CheckView(shell);
            if(args.Length>0 && (args[0]=="real"||args[0]=="real-ui")){
                shell.Input.Text="Chrome";shell.Start();
                shell.Input.Text="微信";shell.Start();
                for(int i=0;i<(Engine.CommandTimeout+5)*4;i++){Pump(250);if(((Button)shell.Win.FindName("Go")).Content.ToString()=="搜索")break;}
                var group=shell.Results.Items.OfType<Entry>().First().Group;
                Check(group!=null&&group.Latest!=null,"aggregated online versions");
                Snap(shell,"app");
                var filter=(StackPanel)shell.Win.FindName("Filters");
                ((Button)filter.Children[3]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(200);
                var rs=shell.Results.Items.OfType<Entry>().ToList();
                Console.WriteLine("rows="+rs.Count+" "+((TextBlock)shell.Win.FindName("Status")).Text);
                Check(rs.Any(x=>x.Target=="Tencent.WeChat.Universal")&&!rs.Any(x=>x.Target=="Google.Chrome"),"parallel UI search / cancellation");
                shell.Results.SelectedItem=rs.First(x=>x.Type=="在线"&&x.Target=="Tencent.WeChat.Universal");
                for(int i=0;i<(Engine.CommandTimeout+5)*5;i++){Pump(200);if(((Entry)shell.Results.SelectedItem).Loaded)break;}
                Check(((Entry)shell.Results.SelectedItem).Url!=null,"online selection received URL");
                Check(!rs.Any(x=>x.Type=="已装"&&x.Version!=null&&x.Version.StartsWith("Tencent.")),"versioned display names");
                Pump(250);Snap(shell,"online");
                ((Button)filter.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(200);
                Check(shell.Results.Items.OfType<Entry>().All(x=>x.Type=="本地"),"filter");
                Snap(shell,"files");
                shell.Input.Text="微信 3.9";shell.Start();WaitFor(shell,90);
                var historical=shell.Results.Items.OfType<Entry>().First().Group;
                Check(historical.Recommended!=null&&historical.Recommended.Version.StartsWith("3.9.")&&historical.Latest!=null,"live 3.9 requested and stable retained");
                Snap(shell,"version");
                var old=historical.Recommended.Preferred;
                Engine.Details(old,token);
                Check(old.Target=="Tencent.WeChat"&&old.Url!=null&&old.Hash.Length==64,"historical installer metadata");
                Console.WriteLine(old.Version+" "+new Uri(old.Url).Host);
            }
            ((CheckBox)shell.Win.FindName("Net")).IsChecked=false;
            shell.Input.Text="Chrome";shell.Start();
            Console.WriteLine("Started");for(int i=0;i<50;i++){Pump(200);if(((Button)shell.Win.FindName("Go")).Content.ToString()=="搜索")break;}
            Console.WriteLine("offline rows="+shell.Results.Items.Count);
            Snap(shell,"local");
            app.Shutdown();return 0;
        }catch(Exception ex){Console.WriteLine(ex.GetType()+" "+ex.Message);Console.WriteLine(ex.StackTrace);return 1;}
    }
}
