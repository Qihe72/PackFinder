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
        var primary=(Button)buttons[1];
        primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i=0;i<80&&dialog.Running;i++)Pump(50);
        Check(!dialog.Running&&primary.Content.ToString()=="继续下载","pause button");Snap(dialog.View,"paused");
        Volatile.Write(ref hold,0);primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int i=0;i<200&&dialog.Running;i++)Pump(50);
        Console.WriteLine("resume bytes="+dialog.Job.Resumed+" complete="+dialog.Complete+" label="+primary.Content);
        if(!dialog.Complete){
            Snap(dialog.View,"resume-error");
            foreach(TextBlock l in ((StackPanel)dialog.View.Content).Children.OfType<TextBlock>())Console.WriteLine(l.Text);
        }
        Check(dialog.Complete&&dialog.Job.Resumed>0&&primary.Content.ToString()=="定位安装包","resume and locate button");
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
        var q=new Intent("微信 3.9");
        foreach(var phrase in new[]{"packet tracer","PacketTracer","Cisco Packet Tracer","思科模拟器","packet tracer 官网下载"}){
            var pt=new Intent(phrase);
            var pages=Sources.DirectoryPages(pt);
            pages.Add(new Entry{Type="在线",Name="官网",Source="第三方网站",Page="https://www.netacad.com.example.org",Risk=true,Version="99.0"});
            var cisco=AppGroup.Build(pages,pt).First();
            Check(cisco.Website!=null&&cisco.Website.Page=="https://www.netacad.com/cisco-packet-tracer"&&cisco.Recommended==null,"official Cisco page "+phrase);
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
    static void Views(Shell shell){
        Click(shell,"History");
        Check(((TextBlock)shell.Win.FindName("Welcome")).Text.Contains("版本"),"version entrance");
        Click(shell,"Home");Click(shell,"OnDevice");WaitFor(shell,12);
        Check(shell.Results.Items.Count>0&&shell.Results.Items.OfType<Entry>().All(e=>e.Type=="已装"),"local applications entrance");
        Click(shell,"Home");shell.Inspect(typeof(Checks).Assembly.Location);WaitFor(shell,10);
        Check(shell.Results.Items.OfType<Entry>().Single().Hash.Length==64,"identify entry computes SHA256");
        Snap(shell,"identify");Click(shell,"Home");
        Check(((Grid)shell.Win.FindName("Landing")).IsVisible,"return to landing");
    }
    [STAThread] static int Main(string[] args){
        try{
            string apk=args.Length>1&&args[0]=="lookup"?Path.GetFullPath(args[1]):null;
            Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
            if(args.Length>0&&args[0]=="lookup"){Lookup(apk);return 0;}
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
