using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace PackFinder {
public partial class Shell {
    public Window Win;
    public TextBox Input;
    public ListBox Results;
    StackPanel detail;
    TextBlock status,elapsed;
    CancellationTokenSource cancel=new CancellationTokenSource();
    CancellationTokenSource infoCancel;
    List<Entry> files=new List<Entry>(),reg=new List<Entry>(),online=new List<Entry>(),listed=new List<Entry>(),rows=new List<Entry>();
    string[] tabs={"全部","本地","已装","在线"};
    string[] labels={"应用","本地文件","已安装","在线来源"};
    string[] scopes={"常用目录","全盘搜索","指定目录"};
    int filter,mode,pending;
    string folder,scanStatus,netStatus,listStatus;
    Query query;
    bool refreshing;
    Stopwatch watch=new Stopwatch();
    DispatcherTimer clock=new DispatcherTimer();
    Entry Current {get{return Results.SelectedItem as Entry;}}
    T Get<T>(string s) where T:class{return (T)Win.FindName(s);}
    static Brush Ink(string s){return (Brush)new BrushConverter().ConvertFromString(s);}
    public Shell(){
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))Win=(Window)XamlReader.Load(stream);
        var build=Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyFileVersionAttribute>().Version;
        Get<TextBlock>("VersionBadge").Text=new Version(build).ToString(3);
        Win.MaxHeight=Math.Max(605,SystemParameters.WorkArea.Height);
        Win.Width=Math.Min(Win.Width,SystemParameters.WorkArea.Width-20);
        Input=Get<TextBox>("QueryBox"); Results=Get<ListBox>("Results");detail=Get<StackPanel>("Detail");
        status=Get<TextBlock>("Status");elapsed=Get<TextBlock>("Time");
        Get<Button>("Go").Click+=(s,e)=>{if(pending>0&&query!=null&&Input.Text.Trim()==activeInput)Stop();else Start();};
        Get<Button>("Clear").Click+=(s,e)=>{Input.Clear();Input.Focus();};
        Get<Button>("Scope").Click+=(s,e)=>ChooseScope();
        Get<CheckBox>("Net").Click+=(s,e)=>{Get<CheckBox>("Deep").IsEnabled=Online;if(IsSearching)Start();else if(query==null)Landing(history);else if(inspecting)Draw(Current);};
        Get<Button>("WebButton").Click+=(s,e)=>{
            if(query==null||plan==null)return;
            OpenSite(plan.Known!=null&&(plan.Known.HasWebsite||plan.Known.Home.EndsWith("/releases/latest"))?plan.Known.DownloadPage(plan.Platform):"https://www.bing.com/search?q="+Uri.EscapeDataString(plan.Name+" "+plan.Platform+" 官网 下载"));
        };
        Get<Button>("PasteBrowser").Click+=(s,e)=>PasteBrowser();
        Input.TextChanged+=(s,e)=>{
            bool empty=Input.Text.Trim().Length==0;
            Get<TextBlock>("Hint").Visibility=Input.Text.Length>0?Visibility.Hidden:Visibility.Visible;
            Get<Button>("Clear").Visibility=empty?Visibility.Collapsed:Visibility.Visible;
            if(empty)Reset();
            else Get<Button>("Go").Content=DirectLink.LooksLike(Input.Text)?"检测链接":pending>0&&Input.Text.Trim()==activeInput?"停止":"搜索";
        };
        Input.KeyDown+=(s,e)=>{
            if(e.Key==Key.Enter){e.Handled=true;Start();}
            if(e.Key==Key.Down&&Results.Items.Count>0){Results.Focus();Results.SelectedIndex=0;e.Handled=true;}
        };
        Win.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){if(pending>0)Stop();else Home();e.Handled=true;}
            if(e.Key==Key.K&&Keyboard.Modifiers==ModifierKeys.Control){Input.Focus();Input.SelectAll();e.Handled=true;}
        };
        Results.SelectionChanged+=(s,e)=>{if(!refreshing){pinned=true;moreSites=false;displayCount=plan!=null&&plan.History?24:8;Select();}};
        InitializeWorkspace();
        for(int i=0;i<4;i++){
            int index=i;var b=Btn("",()=>{pinned=false;filter=index;Refresh();});
            b.Margin=new Thickness(0,0,5,0);Get<StackPanel>("Filters").Children.Add(b);
        }
        clock.Interval=TimeSpan.FromMilliseconds(150);clock.Tick+=(s,e)=>Tick();
        Win.Closing+=(s,e)=>{
            var running=downloads.Values.Where(d=>d.Running).ToList();
            if(running.Count==0)return;
            e.Cancel=true;
            if(exiting || !Confirm("仍有安装包在下载。暂停并退出寻包？\n支持分段的下载会保留进度。"))return;
            exiting=true;
            foreach(var job in running)job.Pause();
            var wait=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
            wait.Tick+=(sender,args)=>{
                if(downloads.Values.Any(d=>d.Running))return;
                wait.Stop();Win.Close();
            };
            wait.Start();
        };
        Win.Closed+=(s,e)=>{cancel.Cancel();if(infoCancel!=null)infoCancel.Cancel();clock.Stop();};
        Win.Loaded+=(s,e)=>Input.Focus();
        Reset();SetupBridge();
    }
    public static Button Btn(string label,Action click){
        var b=new Button{Content=label};
        b.Click+=(s,e)=>{try{click();}catch(Exception ex){MessageBox.Show(ex.Message,"寻包",MessageBoxButton.OK,MessageBoxImage.Warning);}};
        return b;
    }
    void ChooseScope(){
        var anchor=Get<Button>("Scope");
        var menu=new ContextMenu{PlacementTarget=anchor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        for(int i=0;i<3;i++){
            int n=i;
            var item=new MenuItem{Header=new[]{"常用目录  ·  下载、桌面等","全盘搜索  ·  所有固定磁盘","选择文件夹…"}[n],IsChecked=mode==i,Padding=new Thickness(9,7,12,7)};
            item.Click+=(s,e)=>{
                if(n==2){string picked=Pick("选择要搜索的文件夹",folder??Engine.Downloads);if(picked==null)return;folder=picked;}
                mode=n;anchor.Content=scopes[n]+"   ▾";anchor.ToolTip=n==2?folder:"选择本地搜索范围";
                if(IsSearching)Start();else if(query==null)Reset();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    static string Pick(string title,string initial){
        using(var dlg=new Forms.FolderBrowserDialog{Description=title,SelectedPath=initial,ShowNewFolderButton=true}){
            return dlg.ShowDialog()==Forms.DialogResult.OK?dlg.SelectedPath:null;
        }
    }
    void Tick(){
        bool waiting=pending>0&&watch.Elapsed.TotalSeconds>8&&netStatus=="正在查 WinGet"&&scanStatus!="正在查找文件";
        elapsed.Text=(pending==0?(filter==0?groups.Count+" 个应用 · "+groups.Sum(g=>g.Items.Count)+" 条记录":"共 "+rows.Count+" 条")+"  ·  ":waiting?"等待 WinGet  ·  ":"搜索中  ·  ")+watch.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
    }
    void Stop(){
        cancel.Cancel();pending=0;watch.Stop();clock.Stop();Get<Button>("Go").Content="搜索";
        status.Text="已停止搜索，保留当前结果";elapsed.Text="已停止";Refresh();
    }
    void ClearLists(){files.Clear();reg.Clear();online.Clear();listed.Clear();filter=0;}
    void Reset(){
        cancel.Cancel();clock.Stop();pending=0;query=null;plan=null;activeInput="";inspecting=browsing=pinned=false;ClearLists();Landing(false);
        status.Text=mode==2?folder:mode==1?"本地范围    所有固定磁盘":"本地范围    下载、桌面和常用软件目录";status.ToolTip=status.Text;
        Get<Button>("WebButton").Visibility=Visibility.Collapsed;Get<Button>("Go").Content="搜索";
        elapsed.Text="Ctrl + K   聚焦搜索";Refresh();
    }
    public void Start(){
        if(DirectLink.LooksLike(Input.Text)){DirectDialog(Input.Text.Trim(' '));return;}
        if(Input.Text.Length>110||Input.Text.Contains("://")){MessageBox.Show(Win,"请输入完整下载链接或不超过 110 字符的名称。","寻包");return;}
        var p=new Intent(Input.Text,platform,history);
        var q=p.Query;
        if(q.Terms.Length==0 || q.Raw.StartsWith("-") || q.Raw.Contains("\"") || q.Raw.Any(Char.IsControl)){
            if(Input.Text.Trim()==""){Input.Focus();status.Text="先输入软件名称、文件名或包 ID。";return;}
            if(p.Installed&&p.Name==""){BrowseInstalled();return;}
            status.Text="请输入有效的软件名称，不能以短横线开头或包含双引号。";Input.Focus();return;
        }
        if(!p.FileName&&Regex.IsMatch(p.Name,@"^(?:[a-zA-Z]:|\\\\)|\\|://")){
            status.Text="请拖入安装包进行识别，或输入应用名称。";return;
        }
        Begin(p);var token=cancel.Token;
        if(p.ExplicitPlatform&&!p.FileName)SetPlatform(p.Platform);
        bool net=Online&&!p.Local&&!p.Installed;
        int scope=mode;string dir=folder;
        filter=p.Local?1:p.Installed?2:0;
        Get<Button>("WebButton").Visibility=net?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("WebButton").Content=p.Known!=null&&p.Known.HasWebsite?"官网下载  ↗":p.Known!=null&&p.Known.Home.EndsWith("/releases/latest")?"项目下载  ↗":"搜索官网  ↗";
        netStatus=net?"联网搜索":"仅本机";
        if(!p.Installed){
            pending++;scanStatus="正在查找文件";
            Work(token,()=>{
                string result;var local=Engine.Scan(q,scope,dir,token,partial=>{
                    Win.Dispatcher.BeginInvoke(new Action(()=>{if(!token.IsCancellationRequested){files=partial;Refresh();}}));
                },out result);
                return new Action(()=>{files=local;scanStatus=result;});
            },err=>scanStatus=err);
        }
        if(!p.Local&&(p.Platform=="Windows"||p.Platform=="全部"||p.Installed)){
            pending++;
            Work(token,()=>{var r=Engine.Installed(q,token);return new Action(()=>reg=r);},err=>listStatus="系统列表不可用");
        }
        if(net)FindSources(p,token);
        UpdateStatus();Refresh();Tick();
    }
    async void Work(CancellationToken token,Func<Action> fetch,Action<string> onError){
        try{var apply=await Task.Run(fetch);if(!token.IsCancellationRequested)apply();}
        catch(Exception ex){if(!token.IsCancellationRequested)onError(ex.Message);}
        if(token.IsCancellationRequested)return;
        pending--;
        if(pending==0){clock.Stop();watch.Stop();Get<Button>("Go").Content="搜索";}
        UpdateStatus();Refresh();Tick();
    }
    void UpdateStatus(){
        string hint=inspecting?"安装包识别":browsing?"本机应用":plan.Summary;
        if(providers.ContainsKey("WinGet")&&providers["WinGet"]=="暂不可用")netStatus="WinGet 不可用";
        int unavailable=providers.Count(x=>x.Value=="暂不可用"||x.Value=="请求受限"||x.Value=="超时");
        status.Text=String.Join("    ·    ",new[]{unavailable>0?unavailable+" 个来源未完成（悬停查看）":"",hint,scanStatus,netStatus,listStatus}.Where(x=>!String.IsNullOrEmpty(x)));
        status.ToolTip=status.Text+"\n"+String.Join("\n",providers.Select(x=>x.Key+"   "+x.Value));
    }
    List<Entry> MergeInstalled(){
        var merged=listed.ToList();
        foreach(var r in reg){
            var m=listed.FirstOrDefault(x=>x.Version==r.Version && (Query.Norm(x.Name)==Query.Norm(r.Name)||
                (query!=null && query.Score(x.Name)==0&&query.Score(r.Name)==0)));
            if(m==null)merged.Add(r);
            else{m.Launch=r.Launch;m.ProgramFile=r.ProgramFile;m.Site=r.Site;m.Vendor=r.Vendor;m.Note=r.Target;}
        }
        return merged;
    }
    void Refresh(){
        var old=Current;
        var all=files.Concat(MergeInstalled()).Concat(online).Where(x=>plan==null||inspecting||browsing||plan.Fits(x))
            .GroupBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).Select(g=>g.First())
            .OrderBy(x=>x.Rank>=4?2:x.Guess?1:0)
            .ThenByDescending(x=>x.Source=="官网"&&!x.Risk)
            .ThenByDescending(x=>plan!=null&&plan.Version!=""&&Releases.Matches(x.Version,plan.Version))
            .ThenBy(x=>x.Type=="本地"?0:x.Type=="已装"?1:2).ThenBy(x=>x.Rank)
            .ThenBy(x=>x.Preview||Releases.IsPreview(x.Version)).ThenBy(x=>x.Name)
            .ThenByDescending(x=>Releases.SortKey(x.Version),StringComparer.Ordinal).ToList();
        groups=plan==null?new List<AppGroup>():AppGroup.Build(all,plan);
        rows=filter==0?groups.Select(g=>g.Overview).ToList():all.Where(x=>x.Type==tabs[filter]).ToList();
        var panel=Get<StackPanel>("Filters");
        for(int i=0;i<4;i++){
            var b=(Button)panel.Children[i];int count=i==0?groups.Count:all.Count(x=>x.Type==tabs[i]);
            b.Content=labels[i]+(query==null?"":"  "+count);
            b.Foreground=Ink(i==filter?"#FFFFFF":"#526784");b.Background=Ink(i==filter?"#233956":"#E7ECF4");
        }
        refreshing=true;
        Results.ItemsSource=rows;
        var keep=rows.FirstOrDefault(x=>old!=null&&x.Key==old.Key&&(pinned||x==rows.FirstOrDefault()||filter!=0));
        Results.SelectedItem=keep??rows.FirstOrDefault();
        refreshing=false;
        Get<StackPanel>("Empty").Visibility=rows.Count>0?Visibility.Collapsed:Visibility.Visible;
        Get<TextBlock>("EmptyTitle").Text=inspecting?"安装包识别":pending>0?"正在查找…":"没有找到匹配项";
        Get<TextBlock>("EmptyDesc").Text=inspecting?scanStatus:pending>0?"先显示已找到的结果":"试试英文名、切换分类或扩大本地搜索范围";
        if(keep!=null){Draw(keep);}else {Select(); if(Current!=null)Results.ScrollIntoView(Current);}
    }
    static Version Parsed(string v){Version r;return Version.TryParse((v??"").Trim().TrimStart('v','V'),out r)?r:null;}
    async void Select(){
        if(infoCancel!=null)infoCancel.Cancel();
        var e=Current;Get<ScrollViewer>("DetailScroll").ScrollToTop();Draw(e);
        if(e==null)return;
        if(e.Type=="已装"&&e.Extra!=null&&e.ProgramFile==null){
            infoCancel=new CancellationTokenSource();var token=infoCancel.Token;
            try{
                await Task.Delay(120,token);
                string exe=await Task.Run(()=>Engine.ResolveFile(e.Name,e.Extra,e.Target,token));
                if(token.IsCancellationRequested)return;
                e.ProgramFile=exe;e.Extra=null;
                if(Current==e)Draw(e);
            }catch(OperationCanceledException){}catch(Exception){e.Extra=null;}
            return;
        }
        if(!e.IsWinget||e.Loaded)return;
        infoCancel=new CancellationTokenSource();var ct=infoCancel.Token;
        try{await Task.Delay(140,ct);await Task.Run(()=>Engine.Details(e,ct));}
        catch(OperationCanceledException){return;}
        catch(Exception ex){if(!ct.IsCancellationRequested){e.Loaded=true;e.Note=ex.Message;}}
        if(!ct.IsCancellationRequested&&Current==e)Draw(e);
    }
    void Text(string text,double size=13,string color="#5E728C",bool bold=false,double top=0){
        if(String.IsNullOrWhiteSpace(text))return;
        detail.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,LineHeight=Math.Ceiling(size*1.56),FontSize=size,Foreground=Ink(color),
            FontWeight=bold?FontWeights.DemiBold:FontWeights.Normal,Margin=new Thickness(0,top,0,0)});
    }
    void Heading(string name,string desc){Text(name,15,"#1C3250",true,16);Text(desc,13,"#5F7189",false,4);}
    void Line(){detail.Children.Add(new Border{Background=Ink("#E5EAF1"),Height=1,Margin=new Thickness(0,17,0,2)});}
    Button ActionButton(string text,Action click,bool primary=false,Panel panel=null){
        var btn=Btn(text,click);btn.Margin=new Thickness(0,8,panel==null?0:6,0);
        if(primary)btn.Style=(Style)Win.FindResource("Primary");
        (panel??detail).Children.Add(btn);return btn;
    }
    WrapPanel Actions(){var p=new WrapPanel();detail.Children.Add(p);return p;}
    void Draw(Entry e){
        detail.Children.Clear();
        if(e!=null&&e.Group!=null){Overview(e.Group);return;}
        if(e!=null){
            BackToGroup(e);
            if(e.Type=="在线"&&!e.IsWinget){SourceDetails(e);return;}
        }
        if(inspecting&&e==null){Text("安装包识别",18,"#172943",true);Heading("仅在本机读取",scanStatus);ActionButton("重新选择文件",ChoosePackage);return;}
        if(e==null){
            Text(query==null?"搜索范围":"本次查询",18,"#192C45",true);
            if(query==null){
                Text("按 Enter 搜索，点选结果查看详情。",13,"#637793",false,6);Line();
                Heading("本地安装包",mode==2?folder:mode==1?"遍历本机固定磁盘，跳过系统和缓存目录。":"查下载目录、桌面和常用软件目录。也会查看上级文件夹、EXE 产品信息及 APK 包名。");
                Heading("已安装应用","查看本机版本，与 WinGet 收录的版本对比。");
                Heading("在线软件包","查看来源、复制安装包直链，或只下载到指定文件夹。");
                Line();Text("关闭「联网搜索」可以离线查找。",12,"#556B88",false,12);
            }else{
                Heading(query.Raw,query.Online!=query.Raw?"WinGet 查询名  "+query.Online:"");Text(scanStatus,13,"#62748B",false,12);Text(netStatus);Text(listStatus);
                if(pending==0){
                    Text("文件被改名或在其他位置？选中包含应用名称的上级文件夹，再按应用名或文件名查找。",13,"#62748B",false,10);
                    ActionButton("选择搜索范围",ChooseScope);
                    ActionButton("重新搜索",Start);
                }
            }
            return;
        }
        Text(e.Kind+"   /   "+(e.Type=="本地"?Path.GetExtension(e.Target).TrimStart('.').ToUpperInvariant():e.Type=="已装"?"此电脑":"在线软件包"),12,e.Hue,true);
        Text(e.Name,20,"#172943",true,8);
        if(!String.IsNullOrEmpty(e.Version))Text("版本   "+e.Version,14,"#334C69",true,5);
        Text(e.Vendor,12,"#5B718D",false,5);Line();
        if(e.Type=="本地"){
            FileIdentification(e);
            Text("本地位置",12,"#627996",true,12);Text(e.Target,13,"#293F5C",false,4);
            Text((e.Bytes<1048576?(e.Bytes/1024d).ToString("0.0")+" KB":(e.Bytes/1048576d).ToString("0.0")+" MB")+"   ·   "+e.Note,12,"#906015",false,9);
            Line();ActionButton("在文件夹中显示",()=>Reveal(e.Target),true);
            ActionButton("复制完整路径",()=>Copy(e.Target));
        }else if(e.Type=="已装"){
            if(e.ProgramFile!=null){
                if(e.Note!=null)Text(e.Target,13,"#334A67",false,10);
                Text(e.ProgramFile,13,"#334A67",false,7);
                ActionButton("打开安装目录并选中主程序",()=>Reveal(e.ProgramFile),true);
                ActionButton("复制主程序路径",()=>Copy(e.ProgramFile));
            }else{
                Text(e.Target,13,"#334A67",false,12);Text(e.Note,12,"#617590",false,5);
                string loc=e.Note??e.Target;
                if(Path.IsPathRooted(loc)&&Directory.Exists(loc)){
                    Text("未能确认主程序，只找到了软件登记的目录。",12,"#905909",false,7);
                    ActionButton("打开登记目录",()=>OpenFolder(loc));
                }else Text("未找到可确认的本地路径。",12,"#905909",false,7);
            }
            ActionButton("查找安装包和历史版本",()=>LookUp(e));
            string latest=e.NewVersion;
            var match=online.Where(x=>x.IsWinget&&x.Target==e.Target&&!x.Preview&&!Releases.IsPreview(x.Version)).OrderByDescending(x=>Releases.SortKey(x.Version),StringComparer.Ordinal).FirstOrDefault();
            if(match!=null)latest=match.Version;
            if(!String.IsNullOrEmpty(latest))Compare(e.Version,latest);
            if(match!=null)ActionButton("查看在线安装包",()=>Jump(match),e.ProgramFile==null);
            if(e.Launch!=null)ActionButton("启动应用",()=>{if(Confirm("启动此应用？\n\n"+e.Launch))Process.Start(new ProcessStartInfo(e.Launch){UseShellExecute=true});});
            ActionButton("管理或卸载  ↗",()=>Process.Start(new ProcessStartInfo("ms-settings:appsfeatures"){UseShellExecute=true}));
            Text("卸载由 Windows 设置处理，需手动确认。",12,"#637793",false,9);
            if(e.Site!=null)ActionButton("访问软件主页  ↗",()=>OpenSite(e.Site));
        }else{
            Text(e.Target,13,"#3F5674",true,11);
            if(e.Rank>=4)Text("仅关键词相关，请先核对名称和发布者。",12,"#905909",false,5);
            var installed=listed.FirstOrDefault(x=>x.Target==e.Target);
            if(installed!=null)Compare(installed.Version,e.Version);
            if(!e.Loaded)Text("正在读取发布者和安装包地址…",13,"#5F7189",false,8);
            else{
                if(e.Url!=null)Text("下载来源   "+new Uri(e.Url).Host,13,"#465E7E",false,7);
                else Text(e.Note??"此软件包未返回安装程序直链。",12,"#95601B",false,7);
                if(e.Site!=null)Text("软件主页   "+new Uri(e.Site).Host,13,"#465E7E",false,5);
            }
            if(e.Loaded)PackageFacts(e);
            Line();
            if(!e.Loaded)ActionButton("正在获取下载信息…",()=>{},true).IsEnabled=false;
            else if(Transfer.Eligible(e)){
                ActionButton("只下载安装包",()=>{e.UseMirror=false;Download(e);},true).ToolTip="官方源优先，可暂停、续传并校验主安装包";
            }else{
                Text("未确认可离线分发的直链、格式或校验值，下载交由 WinGet 处理。",12,"#62748B",false,6);
                ActionButton("用 WinGet 下载",()=>Operation(e,true),true);
            }
            ActionButton(installed==null?"通过 WinGet 安装":"通过 WinGet 更新",()=>Operation(e,false));
            var action=Actions();
            if(Transfer.EligibleMirror(e))ActionButton("从"+(e.MirrorSource??"镜像")+"下载",()=>{e.UseMirror=true;Download(e);},false,action).ToolTip=e.MirrorNote;
            if(Transfer.Eligible(e))ActionButton("WinGet 下载",()=>Operation(e,true),false,action).ToolTip="使用独立终端，按 WinGet 规则下载清单和依赖";
            if(e.Url!=null){
                ActionButton("复制下载链接",()=>CopyLink(e.Url),false,action);
                ExternalMenuButton(e.Url,e.Hash,action);
            }
            string command=Engine.InstallCommand(e);
            if(command!=null)ActionButton("复制安装命令",()=>Copy(command),false,action).ToolTip=command;
            if(e.Site!=null)ActionButton("访问主页  ↗",()=>OpenSite(e.Site),false,action).ToolTip=e.Site;
            ActionButton("复制 ID",()=>Copy(e.Target),false,action);
            if(e.Note!=null)ActionButton("重试获取详情",()=>{e.Note=null;e.Loaded=false;Select();});
        }
    }
    void Compare(string current,string latest){
        string msg="已装 "+current+"    /    在线 "+latest;
        var a=Parsed(current);var b=Parsed(latest);
        if(a!=null&&b!=null)msg+="\n"+(a<b?"有较新版本":a>b?"本机版本更高":"版本一致");
        Text(msg,13,"#007568",true,8);
    }
    void Jump(Entry item){filter=3;Refresh();Results.SelectedItem=item;Results.ScrollIntoView(item);}
    internal static bool CopyDownloadLink(Window owner,string value){
        Uri u;
        if(!Uri.TryCreate(value,UriKind.Absolute,out u)||u.Scheme!="https"||u.UserInfo.Length>0)
            throw new Exception("没有可复制的 HTTPS 下载链接。");
        if((u.Query.Length>0||u.Fragment.Length>0)&&MessageBox.Show(owner,"链接可能含临时凭据，可能过期或通过剪贴板同步。仅供本人使用，确认复制？","寻包",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return false;
        Clipboard.SetText(value);return true;
    }
    void CopyLink(string value){
        if(CopyDownloadLink(Win,value))status.ToolTip=status.Text="已复制下载链接 · "+new Uri(value).IdnHost;
    }
    void Copy(string value){Clipboard.SetText(value);status.Text="已复制";status.ToolTip=status.Text;}
    static void OpenSite(string url){string link=Engine.Web(url);if(link!=null)Process.Start(new ProcessStartInfo(link){UseShellExecute=true});}
    static void OpenFolder(string path){if(Directory.Exists(path))Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),Engine.Quote(path)){UseShellExecute=false});}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHParseDisplayName(string name,IntPtr bind,out IntPtr item,uint flags,IntPtr attrs);
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int SHOpenFolderAndSelectItems(IntPtr folder,uint count,IntPtr items,uint flags);
    static void Reveal(string path){
        if(!File.Exists(path))throw new Exception("原文件已经移动或删除，请重新搜索。");
        IntPtr item=IntPtr.Zero;
        try{
            Marshal.ThrowExceptionForHR(SHParseDisplayName(path,IntPtr.Zero,out item,0,IntPtr.Zero));
            if(item==IntPtr.Zero)throw new IOException("无法定位文件："+path);
            Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(item,0,IntPtr.Zero,0));
        }finally{if(item!=IntPtr.Zero)Marshal.FreeCoTaskMem(item);}
    }
    bool Confirm(string message){return MessageBox.Show(Win,message,"寻包",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;}
    HashSet<string> active=new HashSet<string>();
    readonly Dictionary<string,DownloadView> downloads=new Dictionary<string,DownloadView>(StringComparer.OrdinalIgnoreCase);
    bool exiting;
    void Download(Entry e,string defaultDir=null){
        if(exiting)return;
        DownloadView existing;
        var key=e.Direct==null?e.Target+"|"+e.Version+"|"+e.Hash:e.Direct.Key(e.Hash);
        if(downloads.TryGetValue(key,out existing)){existing.Show();return;}
        if(active.Contains(e.Target)){MessageBox.Show(Win,"WinGet 正在处理这个软件。","寻包");return;}
        var dir=defaultDir??Pick("选择保存位置。要断点续传，请选择上次的同一位置。",Engine.Downloads);
        if(dir==null)return;
        var task=new DownloadView(Win,e,dir,Reveal,e.IsWinget?(Action)(()=>Operation(e,true)):null);
        downloads[key]=task;
        task.View.Closed+=(s,args)=>downloads.Remove(key);
        task.Show();task.Start();
    }
    async void Operation(Entry e,bool download){
        if(!e.IsWinget)return;
        var job=downloads.Where(x=>x.Key.StartsWith(e.Target+"|",StringComparison.OrdinalIgnoreCase)&&x.Value.Running).Select(x=>x.Value).FirstOrDefault();
        if(job!=null){job.Show();return;}
        if(active.Contains(e.Target)){MessageBox.Show(Win,"这个软件的任务还在进行中。","寻包");return;}
        string dir=null;
        try{
            if(download){
                dir=Pick("选择安装包保存位置，WinGet 将在其中创建软件包目录",Engine.Downloads);
                if(dir==null)return;
                dir=Path.Combine(dir,e.Target+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            }else if(!Confirm("交给 WinGet 安装或更新？\n\n"+e.Name+"  "+e.Version+"\n"+e.Target+"\n\n请核对发布者和软件包 ID。后续提示会在独立窗口中显示。"))return;
            string args=Engine.PackageArgs(download?"download":"install",e)+" --version "+Engine.Quote(e.Version);
            if(download)args+=" --download-directory "+Engine.Quote(dir);
            active.Add(e.Target);
            status.Text="WinGet 正在处理 "+e.Target+"，请查看独立窗口。";
            using(var proc=Process.Start(new ProcessStartInfo(Engine.Winget,args){UseShellExecute=true})){
                if(proc==null)throw new Exception("请在 WinGet 窗口查看执行结果。");
                await Task.Run(()=>proc.WaitForExit());
                if(!Win.IsVisible)return;
                if(proc.ExitCode==0){
                    status.Text=(download?"下载已完成    ":"操作已完成    ")+e.Target;
                    if(download)OpenFolder(dir);else if(query!=null)Start();
                }else{
                    status.Text="操作未完成    "+e.Target;
                    MessageBox.Show(Win,"WinGet 未完成操作，退出码 0x"+proc.ExitCode.ToString("X8")+"。\n请检查网络、包版本和许可提示。部分软件不支持离线分发。","寻包");
                }
            }
        }catch(Exception ex){MessageBox.Show(ex.Message,"寻包");}finally{active.Remove(e.Target);}
    }
}
public static class Program {
    [STAThread] public static void Main(string[] args){
        if(args.Length>0&&args[0].StartsWith("chrome-extension://",StringComparison.Ordinal)){Bridge.Forward(args[0]);return;}
        try{
            var app=new Application();
            app.DispatcherUnhandledException+=(s,e)=>{MessageBox.Show(e.Exception.Message,"寻包");e.Handled=true;};
            var shell=new Shell();app.Run(shell.Win);
        }catch(Exception ex){MessageBox.Show(ex.ToString(),"寻包");}
    }
}
}
