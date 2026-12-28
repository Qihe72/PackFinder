using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PackFinder {
internal sealed class DownloadView {
    internal readonly Window View;
    internal readonly Transfer Job;
    readonly Button primary,secondary;
    readonly TextBlock phase,percent,amount,speed,info;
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
        View=new Window{Title="寻包  ·  下载安装包",Width=542,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.CanMinimize,
            Background=Paint("#F4F6FA"),FontFamily=owner.FontFamily,UseLayoutRounding=true,FontSize=13};
        if(owner.IsVisible)View.Owner=owner;
        var root=new StackPanel{Margin=new Thickness(23,20,23,20)};
        View.Content=root;
        var title=Label(package.Name,21,"#172943",true);title.TextTrimming=TextTrimming.CharacterEllipsis;title.TextWrapping=TextWrapping.NoWrap;
        Pair(root,title,Label(package.Version,15,"#486182",true),0);
        var from=Label("下载来源   "+new Uri(package.Url).Host,12,"#526784");
        from.Margin=new Thickness(0,6,0,17);from.ToolTip=package.Url;root.Children.Add(from);
        var body=new StackPanel();
        root.Children.Add(new Border{Padding=new Thickness(18,15,18,15),Background=Brushes.White,CornerRadius=new CornerRadius(12),BorderBrush=Paint("#DFE5EF"),BorderThickness=new Thickness(1),Child=body});
        phase=Label("准备下载",15,"#203856",true);percent=Label("",16,"#275DD9",true);
        Pair(body,phase,percent,0);
        progress=new ProgressBar{Height=9,BorderThickness=new Thickness(0),Background=Paint("#E7EEF9"),Foreground=Paint("#275DD9"),Margin=new Thickness(0,13,0,0),IsIndeterminate=true};
        body.Children.Add(progress);
        speed=Label("",13,"#275DD9",true);amount=Label("",13,"#516886");
        Pair(body,amount,speed,9);
        info=Label("正在检测服务器是否支持续传。",12,"#526784");info.Margin=new Thickness(0,10,0,0);
        info.MinHeight=36;info.LineHeight=18;body.Children.Add(info);
        var path=Label("保存到   "+Job.Destination,12,"#5B708C");path.LineHeight=19;path.Margin=new Thickness(2,14,0,5);path.ToolTip=Job.Destination;
        root.Children.Add(path);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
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
        pending=true;prior=0;lastAt=rate=lastData=0;
        stop=new CancellationTokenSource();var token=stop.Token;
        watch.Restart();timer.Start();
        primary.IsEnabled=true;primary.Content="暂停";secondary.Content="关闭";
        phase.Text="正在连接下载源";info.Foreground=Paint("#526784");info.Text="正在检测服务器是否支持续传。";
        try{
            await Task.Run(()=>Job.Run(token));
            Update();complete=true;phase.Text=Job.Phase;phase.Foreground=Paint("#007866");
            progress.IsIndeterminate=false;progress.Value=100;progress.Foreground=Paint("#008B75");
            percent.Text="100%";percent.Foreground=Paint("#007866");speed.Text="";
            info.Text="SHA256 与来源记录一致。安装包已保存，未运行。";
            info.Foreground=Paint("#007866");primary.Content="定位安装包";
        }catch(OperationCanceledException){
            Update();phase.Text="已暂停";primary.Content=Job.Whole?"重新下载":"继续下载";speed.Text="";
            info.Text=Job.Whole?"服务器不支持分段，下次将从头下载。":"进度已保留。重新打开寻包后，请选择同一版本和同一保存位置。";
            progress.IsIndeterminate=false;
        }catch(Exception ex){
            Update();phase.Text="下载未完成";primary.Content="重试";speed.Text="";
            progress.IsIndeterminate=false;secondary.Content=fallback!=null?"改用 WinGet":"关闭";
            info.Foreground=Paint("#A24F10");info.Text=ex.Message+(fallback!=null?"  可重试，或使用 WinGet 独立窗口。":"  请重试或核对原始发布页面。");
        }finally{
            pending=false;primary.IsEnabled=true;watch.Stop();timer.Stop();stop.Dispose();stop=null;
            if(closing&&View.IsVisible)View.Close();
        }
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
        progress.IsIndeterminate=total<=0;
        if(total>0){
            progress.Value=Math.Min(100.0,got*100d/total);percent.Text=progress.Value.ToString("0.0")+"%";
        }else percent.Text="";
        amount.Text=Size(got)+(total>0?"  /  "+Size(total):"");
        speed.Text=now-lastData>=3?"等待数据":rate>0?Size(rate)+" / 秒":"";
        string detail=Job.Whole?"服务器不支持分段，重新开始将从头下载。":
            Job.Connections>0?"正在下载 "+Job.Connections+" 个分段":"正在处理下载任务";
        if(Job.Resumed>0)detail+="    ·    已复用 "+Size(Job.Resumed);
        if(Job.Retries>0)detail+="    ·    已重试 "+Job.Retries+" 次";
        if(now-lastData>=4&&Job.Phase.Contains("下载"))detail+="\n已等待 "+(int)(now-lastData)+" 秒，超时后将自动重连。";
        else if(Job.Retries>0)detail+="\n最近一次重试原因："+Job.LastRetry;
        else if(!Job.Whole)detail+="\n支持断点续传，完成后自动校验 SHA256。";
        info.Text=detail;
    }
}
}
