using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace PackFinder {
internal sealed class DownloadView {
    internal readonly Window View;
    internal readonly Transfer Job;
    readonly Button primary,secondary,relay,sourceToggle;
    readonly CheckBox adaptive;
    readonly ComboBox concurrency;
    readonly TextBlock phase,percent,amount,speed,info,from,concurrencyHint;
    readonly ProgressBar progress;
    readonly DispatcherTimer timer=new DispatcherTimer();
    readonly Stopwatch watch=new Stopwatch();
    readonly Action<string> reveal;
    readonly Action fallback;
    CancellationTokenSource stop;
    bool pending,complete,closing;
    long prior;
    double lastAt,rate,lastData;
    static Brush Paint(string hex){return (Brush)new BrushConverter().ConvertFromString(hex);}
    static TextBlock Label(string text,int size,string color,bool bold=false){
        return new TextBlock{Text=text,FontSize=size,Foreground=Paint(color),TextWrapping=TextWrapping.Wrap,FontWeight=bold?FontWeights.DemiBold:FontWeights.Normal};
    }
    static void Pair(Panel panel,FrameworkElement left,FrameworkElement right,int top){
        var row=new DockPanel{Margin=new Thickness(0,top,0,0)};
        DockPanel.SetDock(right,Dock.Right);row.Children.Add(right);row.Children.Add(left);panel.Children.Add(row);
    }
    static string Size(double n){
        if(n<1024)return ((long)n)+" B";
        if(n<1048576)return (n/1024).ToString("0.0")+" KB";
        if(n<1073741824)return (n/1048576).ToString("0.00")+" MB";
        return (n/1073741824).ToString("0.00")+" GB";
    }
    internal DownloadView(Window owner,Entry package,string dir,Action<string> locate,Action winget){
        Job=new Transfer(package,dir);reveal=locate;fallback=winget;
        View=new Window{TaskbarItemInfo=new TaskbarItemInfo(),Title="寻包  ·  下载安装包",Width=542,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.CanMinimize,
            Background=Paint("#F4F6FA"),FontFamily=owner.FontFamily,UseLayoutRounding=true,FontSize=13};
        if(owner.IsVisible)View.Owner=owner;
        var root=new StackPanel{Margin=new Thickness(23,20,23,20)};
        View.Content=root;
        var title=Label(package.Name,21,"#172943",true);title.TextTrimming=TextTrimming.CharacterEllipsis;title.TextWrapping=TextWrapping.NoWrap;
        Pair(root,title,Label(package.Version,15,"#486182",true),0);
        from=Label("下载来源   "+Job.ActiveSourceLabel+(package.Direct==null?"":"\n初始域名   "+package.Direct.Original.IdnHost+"  ·  "+(package.Hash==null?"无参考摘要":"使用手动参考摘要")),12,"#526784");
        from.Margin=new Thickness(0,6,0,17);root.Children.Add(from);
        var body=new StackPanel();
        root.Children.Add(new Border{Padding=new Thickness(18,15,18,15),Background=Brushes.White,CornerRadius=new CornerRadius(12),BorderBrush=Paint("#DFE5EF"),BorderThickness=new Thickness(1),Child=body});
        phase=Label("准备下载",15,"#203856",true);percent=Label("",21,"#275DD9",true);
        Pair(body,phase,percent,0);
        progress=new ProgressBar{Height=16,BorderThickness=new Thickness(0),Background=Paint("#E7EEF9"),Foreground=Paint("#275DD9"),Margin=new Thickness(0,13,0,0),IsIndeterminate=true};
        body.Children.Add(progress);
        speed=Label("",13,"#275DD9",true);amount=Label("",13,"#516886");
        Pair(body,amount,speed,9);
        info=Label("正在检测服务器是否支持续传。",12,"#526784");info.Margin=new Thickness(0,10,0,0);
        info.MinHeight=36;info.LineHeight=18;body.Children.Add(info);
        var path=Label("保存到   "+Job.Destination,12,"#5B708C");path.LineHeight=19;path.Margin=new Thickness(2,14,0,5);path.ToolTip=Job.Destination;
        root.Children.Add(path);
        var copyNotice=Label("",12,"#007866");root.Children.Add(copyNotice);
        var optionsRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,6,0,0)};
        concurrency=new ComboBox{Width=118,Height=26,FontSize=12,Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center,
            ToolTip="选择分段并发路数：默认 4 路；16 路为实验档，可能触发服务器限流。"};
        concurrency.Items.Add(new ComboBoxItem{Content="4 路（默认）",Tag=4});
        concurrency.Items.Add(new ComboBoxItem{Content="8 路",Tag=8});
        concurrency.Items.Add(new ComboBoxItem{Content="16 路（实验）",Tag=16});
        concurrency.SelectedIndex=0;
        concurrencyHint=Label("",12,"#93560C");concurrencyHint.VerticalAlignment=VerticalAlignment.Center;
        concurrency.SelectionChanged+=(s,e)=>{
            int val=SelectedConcurrency();
            Job.MaxConnections=val;
            concurrencyHint.Text=val>=16?"实验档：可能触发限流/429，遇异常将自动降速。":"";
        };
        optionsRow.Children.Add(concurrency);
        if(Job.HasMirror){
            sourceToggle=Shell.Btn(Job.UseMirror?"切回原链":"改用镜像源",()=>{
                if(pending||complete)return;
                Job.UseMirror=!Job.UseMirror;
                from.Text="下载来源   "+Job.ActiveSourceLabel;
                sourceToggle.Content=Job.UseMirror?"切回原链":"改用镜像源";
                copyNotice.Text=Job.UseMirror?"已切换为镜像（仍按来源记录校验，切换来源后将从头下载）":"已切回原链，切换来源后将从头下载";
            });
            sourceToggle.Style=(Style)owner.FindResource(typeof(Button));
            sourceToggle.Padding=new Thickness(9,4,9,4);sourceToggle.FontSize=12;sourceToggle.Margin=new Thickness(0,0,10,0);
            optionsRow.Children.Add(sourceToggle);
        }
        root.Children.Add(optionsRow);
        concurrencyHint.Margin=new Thickness(0,4,0,0);
        root.Children.Add(concurrencyHint);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        var copy=Shell.Btn("复制下载链接",()=>{
            string activeUrl=Job.UseMirror?package.MirrorUrl:package.Url;
            if(Shell.CopyDownloadLink(View,activeUrl))copyNotice.Text="链接已复制";
        });
        relay=Shell.Btn("外部下载器",()=>{
            string activeUrl=Job.UseMirror?package.MirrorUrl:package.Url;
            var menu=new ContextMenu{PlacementTarget=relay,Placement=System.Windows.Controls.Primitives.PlacementMode.Top};
            foreach(var tool in ExternalDownloader.Detect()){
                var itemTool=tool;
                var mi=new MenuItem{Header=itemTool.Name,Padding=new Thickness(10,6,12,6)};
                mi.Click+=(a,b)=>{
                    try{if(ExternalDownloader.Relay(View,itemTool,activeUrl,package.Hash)&&itemTool.CopyOnly)copyNotice.Text="aria2c 命令已复制";}
                    catch(Exception ex){MessageBox.Show(View,ex.Message,"寻包 · 外部下载器",MessageBoxButton.OK,MessageBoxImage.Warning);}
                };
                menu.Items.Add(mi);
            }
            menu.IsOpen=true;
        });
        adaptive=new CheckBox{Content="自动多线程",IsChecked=true,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(0,0,12,0),ToolTip="暂停后可切换。关闭时用单连接继续补齐分段。"};
        if(Job.ForcedSingle){adaptive.IsChecked=false;concurrencyHint.Text="当前直链仅支持单连接，暂停后需重新下载。";}
        adaptive.Checked+=(s,e)=>{concurrency.IsEnabled=!pending&&!complete;concurrencyHint.Text=SelectedConcurrency()==16?"实验档可能触发限流，遇异常将自动降速。":"";};
        adaptive.Unchecked+=(s,e)=>{concurrency.IsEnabled=false;concurrencyHint.Text="";};
        optionsRow.Children.Insert(0,adaptive);
        copy.Style=(Style)owner.FindResource(typeof(Button));copy.Margin=new Thickness(0,0,8,0);
        relay.Style=(Style)owner.FindResource(typeof(Button));relay.Margin=new Thickness(0,0,8,0);
        relay.ToolTip="仅传递无凭据 HTTPS 下载链接，不自动运行安装包";
        buttons.Children.Add(copy);
        buttons.Children.Add(relay);
        secondary=Shell.Btn("关闭",()=>{
            if(!pending&&!complete&&secondary.Content.ToString()=="改用 WinGet"){
                View.Close();fallback();
            }else View.Close();
        });
        primary=Shell.Btn("暂停",()=>{
            if(complete)reveal(Job.Destination);
            else if(pending)Pause();
            else Start();
        });
        var style=(Style)owner.FindResource(typeof(Button));secondary.Style=style;primary.Style=(Style)owner.FindResource("Primary");
        secondary.Margin=new Thickness(0,0,9,0);primary.MinWidth=104;secondary.MinWidth=80;
        buttons.Children.Add(secondary);buttons.Children.Add(primary);root.Children.Add(buttons);
        timer.Interval=TimeSpan.FromMilliseconds(300);timer.Tick+=(s,e)=>Update();
        View.Closing+=(s,e)=>{
            if(!pending)return;
            e.Cancel=true;
            if(closing)return;
            if(MessageBox.Show(View,Job.Whole?"当前服务器不支持续传，关闭后下次需要重新下载。是否关闭？":"暂停并保留进度？下次选择同一版本和同一保存位置即可续传。","寻包",MessageBoxButton.OKCancel,MessageBoxImage.Question)==MessageBoxResult.OK){
                closing=true;Pause();
            }
        };
        View.Closed+=(s,e)=>{timer.Stop();if(pending)stop.Cancel();};
    }
    internal int SelectedConcurrency(){
        var item=concurrency.SelectedItem as ComboBoxItem;
        if(item!=null&&item.Tag is int)return Transfer.NormalizeMaxConnections((int)item.Tag);
        return Transfer.DefaultMaxConnections;
    }
    internal bool Running{get{return pending;}}
    internal bool Complete{get{return complete;}}
    internal void Pause(){
        if(!pending||stop==null)return;
        primary.IsEnabled=false;phase.Text="正在暂停…";stop.Cancel();
    }
    internal void Show(){
        if(!View.IsVisible)View.Show();else{View.WindowState=WindowState.Normal;View.Activate();}
    }
    internal async void Start(){
        if(pending||complete)return;
        Job.Adaptive=adaptive.IsChecked==true;
        Job.MaxConnections=SelectedConcurrency();
        adaptive.IsEnabled=false;concurrency.IsEnabled=false;
        if(sourceToggle!=null)sourceToggle.IsEnabled=false;
        from.Text="下载来源   "+Job.ActiveSourceLabel;
        View.TaskbarItemInfo.ProgressState=TaskbarItemProgressState.Indeterminate;
        pending=true;prior=0;lastAt=rate=lastData=0;
        stop=new CancellationTokenSource();var token=stop.Token;
        watch.Restart();timer.Start();
        primary.IsEnabled=true;primary.Content="暂停";secondary.Content="关闭";
        phase.Text="正在连接下载源";info.Foreground=Paint("#526784");info.Text="正在检测服务器是否支持续传。";
        try{
            await Task.Run(()=>Job.Run(token));
            Update();complete=true;View.TaskbarItemInfo.ProgressState=TaskbarItemProgressState.None;phase.Text=Job.Phase;phase.Foreground=Paint("#007866");
            progress.IsIndeterminate=false;progress.Value=100;progress.Foreground=Paint("#008B75");
            percent.Text="100%";percent.Foreground=Paint("#007866");speed.Text="";
            string peak=Job.PeakConnections>1?"（峰值 "+Job.PeakConnections+" 路并发）":"";
            info.Text="SHA-256 与"+Job.ReferenceLabel+"一致"+peak+"。安装包已保存，未运行。";
            info.Foreground=Paint("#007866");primary.Content="定位安装包";
            if(Job.Inspection!=null){
                var f=Job.Inspection;
                phase.Foreground=info.Foreground=Paint(f.RiskInfo.Level>=RiskLevel.Warning?"#93560C":"#455E80");
                percent.Foreground=progress.Foreground=phase.Foreground;
                from.Text=from.Text.Replace("文件待验真","文件已保存");
                string signer=f.SignatureInfo.SignerName;
                string evidence=f.Signature+(String.IsNullOrWhiteSpace(signer)?"":"\n签名者   "+signer);
                info.Text=evidence+"\n"+(f.RiskInfo.Level>=RiskLevel.Warning?f.RiskInfo.Summary:"未核对预期发布者，请对照官网。")+"\nSHA-256  "+f.Hash;
                info.ToolTip=f.Hash;
            }
        }catch(OperationCanceledException){
            Update();View.TaskbarItemInfo.ProgressState=TaskbarItemProgressState.Paused;phase.Text="已暂停";primary.Content=Job.Whole?"重新下载":"继续下载";speed.Text="";
            info.Text=Job.Whole?"服务器不支持分段，下次将从头下载。":"进度已保留。重新打开寻包后，请选择同一版本和同一保存位置。";
            progress.IsIndeterminate=false;
        }catch(Exception ex){
            Update();View.TaskbarItemInfo.ProgressState=TaskbarItemProgressState.Error;phase.Text="下载未完成";primary.Content="重试";speed.Text="";
            progress.IsIndeterminate=false;secondary.Content=fallback!=null?"改用 WinGet":"关闭";
            info.Foreground=Paint("#A24F10");
            string mirrorHint=Job.UseMirror?"  如镜像未同步此版本，可点击「切回原链」重试。":"";
            info.Text=ex.Message+mirrorHint+(fallback!=null?"  可重试，或使用 WinGet 独立窗口。":"  请重试或核对原始发布页面。");
        }finally{
            pending=false;
            adaptive.IsEnabled=!complete&&!Job.ForcedSingle;
            concurrency.IsEnabled=!complete&&adaptive.IsChecked==true;
            if(sourceToggle!=null)sourceToggle.IsEnabled=!complete;
            primary.IsEnabled=true;watch.Stop();timer.Stop();stop.Dispose();stop=null;
            if(closing&&View.IsVisible)View.Close();
        }
    }
    internal static string Remaining(long left,double perSecond){
        if(left<=0||perSecond<=0)return "";
        double seconds=Math.Ceiling(left/perSecond);
        if(seconds>86400)return "预计超过一天";
        int n=(int)seconds;
        return "约剩 "+(n>=3600?n/3600+" 小时 "+n%3600/60+" 分":n>=60?n/60+" 分 "+n%60+" 秒":n+" 秒");
    }
    internal void Update(){
        if(!pending)return;
        double now=watch.Elapsed.TotalSeconds;
        long got=Interlocked.Read(ref Job.Received),total=Interlocked.Read(ref Job.Total),net=Interlocked.Read(ref Job.NetworkBytes);
        if(net>prior)lastData=now;
        if(now-lastAt>=0.6){
            double sample=(net-prior)/(now-lastAt);rate=rate==0?sample:rate*.5+sample*.5;
            prior=net;lastAt=now;
        }
        phase.Text=stop.IsCancellationRequested?"正在暂停…":Job.Phase;
        bool finishing=total>0&&got>=total;
        progress.IsIndeterminate=total<=0;
        View.TaskbarItemInfo.ProgressState=total<=0?TaskbarItemProgressState.Indeterminate:TaskbarItemProgressState.Normal;
        if(total>0){
            progress.Value=Math.Min(100.0,got*100d/total);View.TaskbarItemInfo.ProgressValue=progress.Value/100;percent.Text=finishing?"100%":Math.Min(99.9,progress.Value).ToString("0.0")+"%";
        }else percent.Text="";
        amount.Text=Size(got)+(total>0?"  /  "+Size(total):"");
        speed.Text=finishing?"":now-lastData>=3?"等待数据":rate>0?Size(rate)+" / 秒":"";
        string detail=Job.Whole?"服务器不支持分段，已从头下载整包。":
            Job.Connections>0?"正在下载 "+Job.Connections+" 个分段":"正在处理下载任务";
        if(finishing)detail="传输已结束，文件尚未交付。";
        else if(total>got&&now>=2&&now-lastData<3&&rate>0&&Job.CooldownSeconds==0)detail+="    ·    "+Remaining(total-got,rate);
        if(Job.Resumed>0)detail+="    ·    已复用 "+Size(Job.Resumed);
        if(Job.Retries>0)detail+="    ·    已重试 "+Job.Retries+" 次";
        if(finishing){info.Text=detail;return;}
        if(Job.CooldownSeconds>0)detail+="\n服务器限流，约 "+Job.CooldownSeconds+" 秒后重试。";
        else if(now-lastData>=4&&Job.Phase.Contains("下载"))detail+="\n已等待 "+(int)(now-lastData)+" 秒，超时后将自动重连。";
        else if(Job.Retries>0)detail+="\n最近一次重试原因："+Job.LastRetry;
        else if(Job.RangeConfirmed)detail+="\n支持断点续传，完成后自动校验 SHA256。";
        info.Text=detail;
    }
}
}
