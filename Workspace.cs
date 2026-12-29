using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;

namespace PackFinder {
public partial class Shell {
    Intent plan;
    bool history,browsing,pinned,inspecting,moreSites;
    string platform="Windows";
    int displayCount=8;
    List<AppGroup> groups=new List<AppGroup>();
    readonly HashSet<string> versionLookups=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> providers=new Dictionary<string,string>();
    readonly HashSet<string> opened=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string activeInput="";
    bool IsSearching{get{return query!=null&&!browsing&&!inspecting;}}
    bool Online{get{return Get<CheckBox>("Net").IsChecked==true;}}
    bool Deep{get{return Online&&Get<CheckBox>("Deep").IsChecked==true;}}
    void InitializeWorkspace(){
        Get<Button>("Platform").Click+=(s,e)=>{
            var button=Get<Button>("Platform");
            var menu=new ContextMenu{PlacementTarget=button,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
            foreach(string os in new[]{"Windows","Android","iOS","全部"}){
                var choice=new MenuItem{Header=os,IsChecked=os==platform,Padding=new Thickness(10,6,12,6)};
                choice.Click+=(a,b)=>{
                    if(plan!=null&&plan.ExplicitPlatform&&!plan.FileName&&Input.Text.Trim()==activeInput)
                        Input.Text=plan.Name+(plan.Version!=""?" "+plan.Version:plan.History?" 历史版本":"")+(plan.Installed?" 已安装":plan.Local?" 本地":"");
                    SetPlatform(os);
                    if(IsSearching)Start();
                };
                menu.Items.Add(choice);
            }
            menu.IsOpen=true;
        };
        Get<Button>("Home").Click+=(s,e)=>Home();
        Get<Button>("FindApp").Click+=(s,e)=>{Landing(false);Input.Focus();if(Input.Text.Trim()!="")Start();};
        Get<Button>("History").Click+=(s,e)=>{Landing(true);Input.Focus();if(Input.Text.Trim()!="")Start();};
        Get<Button>("Identify").Click+=(s,e)=>ChoosePackage();
        Get<Button>("PickAgain").Click+=(s,e)=>ChoosePackage();
        Get<Button>("OnDevice").Click+=(s,e)=>BrowseInstalled();
        Get<CheckBox>("Deep").Click+=(s,e)=>{if(IsSearching)Start();};
        Win.PreviewDragOver+=(s,e)=>{
            if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
            e.Effects=DragDropEffects.Copy;e.Handled=true;
        };
        Win.PreviewDrop+=(s,e)=>{
            var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths==null)return;
            e.Handled=true;
            if(paths.Length!=1||!File.Exists(paths[0])){status.Text="请拖入一个安装包文件。";return;}
            Inspect(paths[0]);
        };
    }
    void SetPlatform(string os){
        platform=os;Get<Button>("Platform").Content=platform+"   ▾";
    }
    void ShowWorkspace(bool show){
        var state=show?Visibility.Visible:Visibility.Collapsed;
        Get<Grid>("Workspace").Visibility=state;Get<Grid>("Toolbar").Visibility=state;
        Get<Grid>("Landing").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        Get<Button>("Home").Visibility=show||history?Visibility.Visible:Visibility.Collapsed;
    }
    void Landing(bool versions){
        history=versions;ShowWorkspace(false);
        Get<TextBlock>("Lead").Text=versions?"版 本 记 录":"安 装 包 查 找 助 手";
        Get<TextBlock>("Welcome").Text=versions?"想找哪个版本？":"想找哪个应用？";
        Get<TextBlock>("Intro").Text=versions?"输入应用名可浏览历史，带上版本号可定位到指定系列":Online?"一起查看本机安装包、已装版本和在线来源":"离线查找安装包，核对本机已有版本";
        Get<TextBlock>("Hint").Text=versions?"输入应用名或指定版本，例如「微信 3.9」":"输入应用名、文件名或指定版本，例如「微信 3.9」";
        var examples=Get<WrapPanel>("Examples");examples.Children.Clear();
        foreach(var t in versions?new[]{"微信 3.9","CC Switch 4.0","7-Zip 24"}:new[]{"微信","CC Switch","寻包","7-Zip"}){
            var b=Btn(t,()=>{Input.Text=t;Start();});b.Margin=new Thickness(3,1,5,1);
            b.Background=Ink("#2BFFFFFF");b.Foreground=Brushes.White;b.Padding=new Thickness(12,6,12,6);
            examples.Children.Add(b);
        }
    }
    void Home(){if(Input.Text!="")Input.Clear();else Reset();Input.Focus();}
    void ChoosePackage(){
        var dlg=new Microsoft.Win32.OpenFileDialog{Multiselect=false,CheckFileExists=true,Title="选择安装包 · 在本机读取，不上传",
            Filter="应用安装包|*."+Engine.SearchExtensions.Replace(";",";*.")+"|所有文件|*.*"};
        if(dlg.ShowDialog(Win)==true)Inspect(dlg.FileName);
    }
    void Begin(Intent p){
        cancel.Cancel();cancel=new CancellationTokenSource();
        if(infoCancel!=null)infoCancel.Cancel();
        ClearLists();plan=p;query=p.Query;activeInput=Input.Text.Trim();
        pinned=false;moreSites=false;opened.Clear();displayCount=p.History?24:8;
        providers.Clear();versionLookups.Clear();browsing=false;inspecting=false;
        ShowWorkspace(true);pending=0;watch.Restart();clock.Start();
        scanStatus=netStatus=listStatus="";
        Get<Button>("Go").Content="停止";Get<Button>("WebButton").Visibility=Visibility.Collapsed;
        refreshing=true;Results.ItemsSource=null;refreshing=false;
    }
    internal void Inspect(string path,string reference=null,string publisher=null){
        if(Input.Text!="")Input.Clear();
        var p=new Intent(Path.GetFileName(path));
        Begin(p);inspecting=true;filter=1;scanStatus="正在读取安装包信息";netStatus="仅本机";
        var ct=cancel.Token;pending=1;UpdateStatus();Refresh();Tick();
        Work(ct,()=>{
            var e=PackageInspector.Identify(path);
            e.ExpectedHash=reference;e.ExpectedPublisher=publisher;
            return new Action(()=>{
                files.Add(e);scanStatus="正在计算 SHA256 和检查数字签名";
                pending++;
                Work(ct,()=>{
                    var data=new Entry{Target=e.Target,Name=e.Name,Extra=e.Extra,Bytes=e.Bytes,Type=e.Type,Source=e.Source,Risk=e.Risk,FolderOnly=e.FolderOnly,ExpectedHash=e.ExpectedHash,ExpectedPublisher=e.ExpectedPublisher};
                    PackageInspector.Verify(data,ct);
                    return new Action(()=>{
                        e.Bytes=data.Bytes;e.Hash=data.Hash;e.Signature=data.Signature;
                        e.SignatureInfo=data.SignatureInfo;e.RiskInfo=data.RiskInfo;
                        scanStatus="识别完成，文件未上传";
                    });
                },err=>{
                    var unknown=new SignatureVerdict{
                        Status=SignatureStatus.Unknown,RawCode=null,RevocationChecked=false,
                        Reason=err,DisplayText="未知 · 校验未完成 · "+err
                    };
                    e.SignatureInfo=unknown;e.Signature=unknown.DisplayText;scanStatus="校验未完成";
                });
            });
        },err=>scanStatus=err);
    }
    void BrowseInstalled(){
        if(Input.Text!="")Input.Clear();
        var p=new Intent("本机应用");p.Name="本机应用";p.Installed=true;
        Begin(p);browsing=true;filter=2;scanStatus="读取系统登记的应用";netStatus="仅本机";
        pending=1;UpdateStatus();Refresh();Tick();
        var ct=cancel.Token;
        Work(ct,()=>{
            var a=Engine.Installed(null,ct);
            return new Action(()=>{reg=a;scanStatus="系统登记的应用 "+a.Count+" 个";});
        },err=>scanStatus=err);
    }
    void AddProvider(string label,Func<List<Entry>> fetch,Action<List<Entry>> apply=null){
        pending++;providers[label]="查询中";
        Work(cancel.Token,()=>{
            var r=fetch();
            return new Action(()=>{
                providers[label]=r.Count+" 条";
                if(apply!=null)apply(r);else Append(r);
            });
        },err=>{providers[label]=err.Contains("受限")?"请求受限":err.Contains("超时")?"超时":"暂不可用";});
    }
    void Append(List<Entry> hits){
        var seen=new HashSet<string>(online.Select(x=>x.Key),StringComparer.OrdinalIgnoreCase);
        online.AddRange(hits.Where(x=>seen.Add(x.Key)));
    }
    void VersionLookup(Entry item){
        if(!item.IsWinget||!versionLookups.Add(item.Target)||cancel.IsCancellationRequested)return;
        var token=cancel.Token;
        if(pending==0){watch.Start();clock.Start();Get<Button>("Go").Content="停止";}
        AddProvider("版本 "+item.Target,()=>Sources.Versions(item,token));
    }
    void FindSources(Intent p,CancellationToken ct){
        bool deep=Deep;
        var q=p.Query;Append(Sources.DirectoryPages(p));
        if(p.Platform=="Windows"||p.Platform=="全部"){
            netStatus="正在查 WinGet";
            AddProvider("WinGet",()=>Engine.Packages(q,false,ct),r=>{
                Append(r);netStatus=r.Count==0?"WinGet 无匹配":"WinGet "+r.Count+" 个包";
                if(p.Known==null||p.Known.Winget==""){
                    var top=r.Where(x=>x.Rank<=1).OrderBy(x=>x.Rank).FirstOrDefault();
                    if(top!=null)VersionLookup(top);
                }
            });
            if(p.Known!=null&&p.Known.Winget!=""){
                VersionLookup(new Entry{Type="在线",Target=p.Known.Winget,Name=p.Known.Display});
                if(p.Known.Id=="wechat")VersionLookup(new Entry{Type="在线",Target="Tencent.WeChat",Name="微信"});
            }
            Work(ct,()=>{var r=Engine.Packages(q,true,ct);return new Action(()=>listed=r);},err=>listStatus="WinGet 已装查询失败，使用系统记录");
            pending++;
        }
        if(p.Platform=="Android"||p.Platform=="全部"){
            if(Sources.AndroidId(p)!="")AddProvider("F-Droid",()=>Sources.Droid(p,ct));
        }
        if(p.Platform=="iOS"||p.Platform=="全部")AddProvider("App Store",()=>Sources.Apple(p,ct));
        if(Sources.Project(p)!=null)AddProvider("GitHub",()=>Sources.GithubReleases(p,deep,ct,items=>{
            Win.Dispatcher.BeginInvoke(new Action(()=>{if(!ct.IsCancellationRequested){Append(items);Refresh();}}));
        }));
        AddProvider("第三方网页",()=>Sources.Search(p,"历史版本 下载",ct));
        if(p.Known!=null&&p.Known.Id=="redalert2")AddProvider("别名检索",()=>Sources.Search(new Intent(Regex.IsMatch(p.Name,"[红紅]")?"Red Alert 2":"红色警戒2",p.Platform),"installer",ct));
        AddProvider("互联网存档",()=>Sources.Archive(p,ct));
        if(deep){
            AddProvider("论坛",()=>Sources.Search(p,"旧版 安装包 论坛",ct));
            AddProvider("网盘",()=>Sources.Search(p,"安装包 网盘",ct));
            AddProvider("项目检索",()=>Sources.Search(p,"site:github.com releases",ct));
        }
    }

    static string OrUnknown(string value){return String.IsNullOrWhiteSpace(value)?"未知":value;}
    static string FileSize(Entry e){return e.SizeText??(e.Bytes>0?(e.Bytes<1048576?(e.Bytes/1024d).ToString("0.0")+" KB":(e.Bytes/1048576d).ToString("0.0")+" MB"):"未知");}
    static string Risk(Entry e){
        if(e.RiskInfo!=null&&!String.IsNullOrEmpty(e.RiskInfo.Summary))return e.RiskInfo.Summary;
        if(e.FolderOnly)return "上级目录匹配，应用身份待核实";
        if(e.Risk)return e.Channel=="网盘分享"||e.Channel=="论坛帖子"?"高风险 · 上传者和文件可能不一致":"待核实 · 第三方提供，可能被重新打包";
        if(e.Type=="本地")return "本机文件 · 来源和真伪需核对";
        if(e.IsWinget)return "WinGet 社区清单 · 核对发布者和下载域名";
        if(e.Channel=="Steam 商店")return "Steam 商店页面 · 请核对发行商和许可，非独立安装包";
        if(e.Channel=="Microsoft Store")return "Microsoft Store 搜索入口，请核对应用和发布者";
        if(e.Channel=="GitHub")return "项目发布页 · 仍需核对仓库、平台与签名";
        if(e.Channel=="F-Droid")return "F-Droid 构建 · 签名可能与其他渠道不同";
        return "请核对发布者和网站域名";
    }
    static string RiskColor(Entry e){
        if(e.RiskInfo!=null){
            if(e.RiskInfo.Level==RiskLevel.Blocked||e.RiskInfo.Level==RiskLevel.High)return "#B42318";
            if(e.RiskInfo.Level==RiskLevel.Warning)return "#995611";
            if(e.RiskInfo.Level==RiskLevel.Info||e.RiskInfo.Level==RiskLevel.None)return "#166F73";
        }
        return e.Risk?"#AB4D10":"#166F73";
    }
    static string SignatureLabel(SignatureStatus status){
        switch(status){
            case SignatureStatus.Valid:return "有效";
            case SignatureStatus.Unsigned:return "无签名";
            case SignatureStatus.Invalid:return "无效";
            case SignatureStatus.Unsupported:return "不支持";
            default:return "未知";
        }
    }
    void ExternalMenuButton(string url,string expectedHash,Panel row){
        Button btn=null;
        btn=ActionButton("外部下载器  ▾",()=>{
            var menu=new ContextMenu{PlacementTarget=btn,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
            foreach(var tool in ExternalDownloader.Detect()){
                var itemTool=tool;
                var mi=new MenuItem{Header=itemTool.Name,Padding=new Thickness(10,6,12,6)};
                mi.Click+=(a,b)=>{
                    try{
                        if(ExternalDownloader.Relay(Win,itemTool,url,expectedHash)&&itemTool.CopyOnly)status.Text="已复制 aria2c 下载命令（不自动执行）";
                    }catch(Exception ex){
                        MessageBox.Show(Win,ex.Message,"寻包 · 外部下载器",MessageBoxButton.OK,MessageBoxImage.Warning);
                    }
                };
                menu.Items.Add(mi);
            }
            if(VerificationPolicy.NormalizeSha256(expectedHash)!=null){
                menu.Items.Add(new Separator());
                var verify=new MenuItem{Header="选择外部下载的文件，核对 SHA-256"};
                verify.Click+=(a,b)=>{
                    var picker=new Microsoft.Win32.OpenFileDialog{Title="选择下载完成的安装包",CheckFileExists=true};
                    if(picker.ShowDialog(Win)==true)Inspect(picker.FileName,expectedHash);
                };
                menu.Items.Add(verify);
            }
            menu.IsOpen=true;
        },false,row);
        btn.ToolTip="仅传递无凭据 HTTPS 下载链接，下载后不自动运行";
    }
    void BackToGroup(Entry item){
        var g=groups.FirstOrDefault(x=>x.Items.Any(y=>y.Key==item.Key));
        if(g==null||browsing||inspecting)return;
        var b=Btn("‹  返回应用概览",()=>{filter=0;Refresh();FocusEntry(g.Overview.Key);});
        b.Foreground=Ink("#255ABD");b.Background=Brushes.Transparent;b.Padding=new Thickness(0,0,0,11);
        b.HorizontalAlignment=HorizontalAlignment.Left;detail.Children.Add(b);
    }
    void FocusEntry(string key){
        Entry target=rows.FirstOrDefault(x=>x.Key==key);
        if(target==null)return;
        pinned=true;Results.SelectedItem=target;Results.ScrollIntoView(target);
    }
    void OpenEntry(Entry e){
        filter=e.Type=="本地"?1:e.Type=="已装"?2:3;
        Refresh();FocusEntry(e.Key);
    }
    void LookUp(Entry e){
        string os=e.SystemName;
        if(os=="Windows"||os=="Android"||os=="iOS")SetPlatform(os);
        var product=Product.Find(e.Package)??Product.Find(e.Product)??Product.Find(AppGroup.CleanName(e));
        var name=product!=null?product.Display:!String.IsNullOrWhiteSpace(e.Product)?e.Product:!String.IsNullOrEmpty(e.Package)&&os=="Android"?e.Package:AppGroup.CleanName(e);
        if(String.IsNullOrWhiteSpace(name)||Regex.IsMatch(name,@"(?i)^(?:setup|install|base\d*)$")){
            status.Text="未识别到明确的应用名，请手动输入后搜索。";Input.Focus();return;
        }
        Input.Text=name;history=true;Start();
    }
    void ReportButton(string hash,bool local,Panel row){
        var url=PackageInspector.ReportUrl(hash);
        if(url==null||!Online)return;
        ActionButton("VirusTotal 查询 ↗",()=>{
            if(Online&&Confirm("将用浏览器向 VirusTotal 提供"+(local?"本机文件":"来源记录")+"的 SHA-256。\n网站可能记录访问。不会上传文件。继续？"))OpenSite(url);
        },false,row);
    }
    void FileIdentification(Entry e){
        if(!inspecting&&String.IsNullOrEmpty(e.Signature)){
            if(!String.IsNullOrEmpty(e.Product))Text("应用名称    "+e.Product,13,"#233E61",true,9);
            if(!String.IsNullOrEmpty(e.Package))Text("包名    "+e.Package,13,"#233E61",false,5);
            Text(Risk(e),12,"#995611",false,8);
            var row=Actions();
            ActionButton("识别文件与校验签名",()=>Inspect(e.Target),false,row);
            if(!e.FolderOnly)ActionButton("查找各版本",()=>LookUp(e),false,row);
            return;
        }
        Text(OrUnknown(e.Product)+"   ·   "+e.SystemName,16,"#224477",true,12);
        Text("包名或产品 ID    "+OrUnknown(e.Package),13,"#53647D",false,6);
        if(!String.IsNullOrEmpty(e.Extra))Text("原始文件名    "+e.Extra);
        Text("版本    "+OrUnknown(e.Version)+(e.ByName?"（文件名推测）":"")+"      发布者    "+OrUnknown(e.Vendor),13,"#53647D",false,5);
        string sigPrefix=e.SignatureInfo!=null?"["+SignatureLabel(e.SignatureInfo.Status)+"]  ":"";
        string sigColor=e.SignatureInfo!=null&&e.SignatureInfo.Status==SignatureStatus.Invalid?"#B42318":
            e.SignatureInfo!=null&&e.SignatureInfo.Status==SignatureStatus.Valid?"#166F73":"#856013";
        Text("签名    "+sigPrefix+(e.Signature??(pending>0?"正在检查…":"未完成")),13,sigColor,false,5);
        if(e.SignatureInfo!=null&&!String.IsNullOrEmpty(e.SignatureInfo.SignerName))
            Text("签名者    "+e.SignatureInfo.SignerName+(e.SignatureInfo.PublisherMatched?"（与预期发布者匹配）":""),12,"#355375",false,3);
        if(e.RiskInfo!=null)Text("风险提示    "+e.RiskInfo.Summary,13,RiskColor(e),e.RiskInfo.Level>=RiskLevel.High,5);
        if(!String.IsNullOrEmpty(e.ExpectedHash)&&!String.IsNullOrEmpty(e.Hash)){
            string matchHex=VerificationPolicy.NormalizeSha256(e.ExpectedHash);
            string actualHex=VerificationPolicy.NormalizeSha256(e.Hash);
            bool exact=matchHex!=null&&actualHex!=null&&String.Equals(matchHex,actualHex,StringComparison.Ordinal);
            Text("参考 SHA256    "+e.ExpectedHash+(exact?"   ✓ 一致":""),12,exact?"#007866":"#53647D",exact,4);
        }
        Text("SHA256    "+(e.Hash??(pending>0?"正在计算…":"未知")),12,"#355375",false,6);
        if(!String.IsNullOrEmpty(e.Hash)&&e.SignatureInfo!=null){
            var checkBar=new DockPanel{LastChildFill=true,Margin=new Thickness(0,6,0,2)};
            var expectedBox=new TextBox{Text=e.ExpectedHash??"",FontSize=12,Padding=new Thickness(7,5,7,5),
                VerticalContentAlignment=VerticalAlignment.Center,ToolTip="粘贴官方/GitHub 公布的 SHA-256（支持 sha256: 前缀）"};
            var verifyBtn=Btn("核对 SHA256",()=>{
                string raw=(expectedBox.Text??"").Trim();
                if(raw.StartsWith("sha256:",StringComparison.OrdinalIgnoreCase))raw=raw.Substring(7).Trim();
                string normalized=VerificationPolicy.NormalizeSha256(raw);
                if(normalized==null){
                    MessageBox.Show(Win,"请输入有效的 64 位十六进制 SHA-256 校验值。","寻包",MessageBoxButton.OK,MessageBoxImage.Warning);
                    return;
                }
                // Re-open the current file. A prior inspection may refer to a different file at the same path.
                Inspect(e.Target,normalized,e.ExpectedPublisher);
            });
            verifyBtn.Margin=new Thickness(6,0,0,0);verifyBtn.Padding=new Thickness(10,5,10,5);
            DockPanel.SetDock(verifyBtn,Dock.Right);checkBar.Children.Add(verifyBtn);checkBar.Children.Add(expectedBox);
            detail.Children.Add(checkBar);
        }
        Text("文件信息可以被改写。请与发布方公布的校验值核对。",12,"#6E7F92",false,4);
        var actions=Actions();
        if(e.Hash!=null)ActionButton("复制 SHA256",()=>Copy(e.Hash),false,actions);
        ReportButton(e.Hash,true,actions);
        if(e.RiskInfo==null||e.RiskInfo.AllowPrimaryAction)ActionButton("查找各版本",()=>LookUp(e),true,actions);
        else ActionButton("查找官方来源",()=>LookUp(e),false,actions);
        Line();
    }
    void PackageFacts(Entry e){
        Text("发布者    "+OrUnknown(e.Vendor)+"      文件大小    "+FileSize(e),13,"#394F6C",false,9);
        if(!String.IsNullOrEmpty(e.Stamp))Text("发布日期    "+e.Stamp,12,"#5F738C",false,5);
        Text("数字签名    未知 · 需取得文件后核验",12,"#62748B",false,5);
        Text("SHA256    "+OrUnknown(e.Hash),12,"#62748B",false,4);
        if(!String.IsNullOrEmpty(e.Hash)){
            var row=Actions();
            ActionButton("复制 SHA256",()=>Copy(e.Hash),false,row);
            ReportButton(e.Hash,false,row);
        }
        if(!String.IsNullOrEmpty(e.Url))Text("文件来源    "+new Uri(e.Url).IdnHost,12,"#365880",false,7);
        if(Transfer.EligibleMirror(e))Text("候选镜像    "+(e.MirrorSource??"镜像")+" · "+new Uri(e.MirrorUrl).IdnHost+"（"+(e.MirrorNote??"下载后仍校验上游 SHA-256")+"）",12,"#166F73",false,4);
        string checksumPage=Sources.UpstreamChecksumUrl(e.Url);
        if(!String.IsNullOrEmpty(checksumPage)){
            var crow=Actions();
            ActionButton("打开上游校验页  ↗",()=>OpenSite(checksumPage),false,crow).ToolTip=checksumPage;
            ActionButton("复制校验页",()=>Copy(checksumPage),false,crow);
        }
        if(e.IsWinget)Text(Risk(e),12,"#976016",false,8);
    }
    void SourceDetails(Entry e){
        Text(e.Channel+"   /   "+(e.Risk&&e.Platform=="未知"?"平台待核实":e.SystemName),12,e.Hue,true);
        Text(e.Name,22,"#153052",true,8);
        Text(e.Extra,14,"#345277",false,5);
        Text("版本    "+OrUnknown(e.Version)+(e.Preview?"   ·   测试版":"")+(e.Risk&&e.Ver!=""?"   ·   标题推测":""),13,"#2F4C73",true,8);
        Text(Risk(e),13,RiskColor(e),true,11);
        if(e.SystemName=="iOS"&&e.Url!=null)Text("IPA 文件不等于已签名可安装版本。请核对签名与设备授权。",12,"#915D1F",false,4);
        Line();
        Text("原始页面    "+new Uri(e.Page).IdnHost,14,"#273F60",true,10);
        Text(e.Page,12,"#365880",false,6);
        if(!String.IsNullOrEmpty(e.Package))Text("包名    "+e.Package,13,"#365880",false,5);
        var actions=Actions();
        bool allowDownload=!e.Risk&&Transfer.Eligible(e)&&(e.RiskInfo==null||e.RiskInfo.AllowPrimaryAction);
        if(allowDownload)ActionButton("只下载安装包",()=>{e.UseMirror=false;Download(e);},true,actions);
        if(allowDownload&&Transfer.EligibleMirror(e))
            ActionButton("从"+(e.MirrorSource??"镜像")+"下载",()=>{e.UseMirror=true;Download(e);},false,actions).ToolTip=e.MirrorNote;
        ActionButton(e.StoreUrl!=null?"在微软商店搜索  ↗":"打开来源  ↗",()=>{
            string url=Sources.Safe(e.Page);
            if(url==null)throw new Exception("来源地址不完整或不是 HTTPS。");
            if(!e.Risk||Confirm("即将打开未经核实的第三方页面。\n\n"+new Uri(url).IdnHost+"\n"+url+"\n\n请核对域名与发布者，不要直接运行来源不明的文件。"))OpenSite(url);
        },!e.Risk&&!allowDownload,actions);
        ActionButton("复制原始链接",()=>Copy(e.Page),false,actions);
        if(!e.Risk&&e.Url!=null){
            ActionButton("复制文件链接",()=>CopyLink(e.Url),false,actions);
            ExternalMenuButton(e.Url,e.Hash,actions);
        }
        if(allowDownload){
            string hint="原链优先 · 下载时自动检测分段并发（默认 4 路，可选 8 / 16 实验档）"+(Transfer.EligibleMirror(e)?" · 有国内同文件镜像可选":"");
            Text(hint,12,"#5F738C",false,4);
        }
        if(e.Risk)Text("仅提供线索。寻包不会自动下载或运行此来源的文件。",12,"#945212",false,8);
        Line();PackageFacts(e);
    }
    static TextBlock Label(string text,double size,string color,bool bold=false){
        return new TextBlock{Text=text,FontSize=size,Foreground=Ink(color),FontWeight=bold?FontWeights.DemiBold:FontWeights.Normal,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    }
    StackPanel Card(string color,string border,int pad=12){
        var box=new StackPanel();
        detail.Children.Add(new Border{Background=Ink(color),BorderBrush=Ink(border),BorderThickness=new Thickness(1),
            Margin=new Thickness(0,8,0,0),CornerRadius=new CornerRadius(10),Padding=new Thickness(pad,pad-2,pad,pad-2),Child=box});
        return box;
    }
    void ItemRow(Entry e,Panel box=null){
        string host=e.Page!=null?new Uri(e.Page).IdnHost:e.Type=="已装"?"本机":e.IsWinget?e.Target:"";
        string label=e.Risk?(e.Channel=="网盘分享"||e.Channel=="论坛帖子"?"高风险":"待核实"):e.FolderOnly?"目录线索":e.ByName?"名称推测":e.Channel;
        bool website=e.Source=="官网"&&!e.Risk&&Sources.Safe(e.Page)!=null;
        var b=Btn(website?"官网下载  ↗":e.Type=="本地"?"查看文件":e.Type=="已装"?"查看位置":"详情  ›",()=>{if(website)OpenSite(e.Page);else OpenEntry(e);});
        b.Padding=new Thickness(11,7,11,7);b.Margin=new Thickness(10,0,0,0);b.VerticalAlignment=VerticalAlignment.Center;
        b.Foreground=Ink(e.Risk?"#97500D":"#2758BD");b.Background=Ink(e.Risk?"#FFE8CC":"#EAF0FE");
        string title=e.Risk?label+"   ·   "+e.Channel+"   ·   "+host:label+(host!=""?"   ·   "+host:"")+(e.Ver==""?"":"   ·   "+e.Ver);
        string info=e.Risk?e.Extra:e.Type=="本地"?e.Name:e.Type=="已装"?e.Name:e.Extra??e.Page??e.Name;
        if(e.Risk&&e.SystemName=="未知")title+="   ·   平台待核实";
        var row=new DockPanel{LastChildFill=true,Margin=new Thickness(0,9,0,3)};
        DockPanel.SetDock(b,Dock.Right);row.Children.Add(b);
        var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        stack.Children.Add(Label(title,13,e.Risk||e.FolderOnly?"#9B510E":"#203F61",true));
        var caption=Label(info,12,"#607590");caption.Margin=new Thickness(0,4,0,0);stack.Children.Add(caption);
        row.Children.Add(stack);row.ToolTip=(info??"")+"\n"+(e.Page??e.Target);
        (box??detail).Children.Add(row);
    }

    void DrawVersion(AppGroup g,VersionLine line){
        bool hit=plan.Version!=""&&Releases.Matches(line.Version,plan.Version);
        string id=g.Id+"|"+line.Version;
        bool open=opened.Contains(id),verified=!line.Unverified;
        var box=Card(hit?"#EFF5FF":"#FBFCFF",hit?"#BED3FA":"#E3EAF3",11);
        var row=new DockPanel{LastChildFill=true};
        bool local=line.Local;
        string mark=line.Unverified?"待核实":line.Preview?"测试版":line==g.Latest?"最新稳定版":line.Released?"历史版":local?"本机文件":"已安装";
        if(hit)mark="指定系列 · "+mark;
        var button=Btn(open?"收起  ▴":line.Items.Count+" 条来源  ▾",()=>{
            if(!opened.Add(id))opened.Remove(id);
            Draw(Current);
        });
        button.Background=Ink(open?"#D8E9FF":"#EDF1F8");button.Padding=new Thickness(10,6,10,6);
        DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
        var text=Label(line.Version+"     "+mark,14,verified&&!line.Preview?"#1F4063":"#9B5612",true);
        row.Children.Add(text);box.Children.Add(row);
        var sources=line.Items.Select(x=>x.Risk?x.Channel+"（待核实）":x.Channel).Distinct();
        var meta=Label(String.Join("   ·   ",sources)+(local&&line.Released?"   ·   本机有同版本文件":""),12,local?"#06756A":"#5D7291");
        meta.Margin=new Thickness(0,3,0,2);box.Children.Add(meta);
        if(open)foreach(var e in line.Items)ItemRow(e,box);
    }
    void Overview(AppGroup g){
        var preferred=g.Recommended;
        var installed=g.Items.Where(x=>x.Type=="已装").ToList();
        var local=g.Items.Where(x=>x.Type=="本地").ToList();
        var sites=g.Items.Where(x=>x.Risk).OrderByDescending(x=>plan.Version!=""&&Releases.Matches(x.Version,plan.Version))
            .ThenBy(x=>x.Channel=="互联网存档").ThenByDescending(x=>Releases.SortKey(x.Version)).ToList();
        Text(g.Platform+"   /   应用概览",12,"#235DCA",true);
        Text(g.Name,23,"#112B49",true,4);
        var channel=g.Items.Where(x=>x.Type=="在线"&&!x.Risk).Select(x=>x.Channel).Distinct();
        if(installed.Count>0||local.Count>0){
            string mark=installed.Count>0?"已安装 "+String.Join("、",installed.Select(e=>OrUnknown(e.Version)).Distinct()):"未查到已装记录";
            Text(mark+"     ·     "+local.Count+" 个本机文件",13,"#09756B",true,4);
        }else if(g.Website==null)Text(String.Join("    ·    ",channel),12,"#5D7390",false,4);
        var website=g.Website;
        if(website!=null)ItemRow(website);
        if(preferred!=null){
            var hero=Card("#EAF3FF","#D0E1FF",15);
            var row=new DockPanel{LastChildFill=true};
            var entry=preferred.Preferred;
            var btn=Btn(entry.Type=="本地"?"查看文件":entry.Type=="已装"?"查看位置":"查看来源  ›",()=>OpenEntry(entry));
            btn.Style=(Style)Win.FindResource("Primary");btn.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(btn,Dock.Right);row.Children.Add(btn);
            var name=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)};
            name.Children.Add(Label((plan.Version==""?"最新稳定版":preferred.Preview?"指定测试版":preferred.Released?"指定版本":"本机匹配")+"    "+preferred.Version,17,"#1B489F",true));
            string hint=entry.Channel+(entry.Page==null?"  ·  "+(entry.IsWinget?entry.Target:entry.Name):"  ·  "+new Uri(entry.Page).IdnHost);
            if(Transfer.Eligible(entry))hint+="  ·  下载时检测多线程";
            var subtitle=Label(hint,12,"#4F6994");subtitle.Margin=new Thickness(0,5,0,0);name.Children.Add(subtitle);
            row.Children.Add(name);hero.Children.Add(row);
            if(preferred.Local&&preferred.Released){
                var file=preferred.Items.First(x=>x.Type=="本地"&&!x.FolderOnly);
                ActionButton("本机有同版本文件，先核对  ›",()=>OpenEntry(file),false,hero);
            }
            if(preferred.Items.Any(x=>x.Type=="已装")&&preferred.Released)
                Text("已安装相同版本。仅需备份时，可选择只下载安装包。",12,"#007665",false,6);
            else if(installed.Count>0&&g.Latest==preferred)Compare(installed.First().Version,g.Latest.Version);
        }else{
            bool waiting=pending>0&&Online&&!cancel.IsCancellationRequested;
            if(plan.Version!="")Text((waiting?"还在查找 ":"未查到可确认的 ")+plan.Version+" 系列"+(g.Latest==null?"":"   ·   当前查到的最新稳定版 "+g.Latest.Version),13,"#995611",true,9);
            else if(website==null&&(channel.Any()||sites.Count>0))Text(waiting?"正在比对版本和发布来源…":"未确认最新稳定版，以下来源可逐一核对。",13,"#92601B",false,9);
        }
        if(plan.Version!=""&&preferred!=null&&g.Latest!=null&&preferred!=g.Latest)
            Text("当前查到的最新稳定版 "+g.Latest.Version+"。旧版可能缺少安全更新，安装前请备份。",12,"#93560C",false,8);
        var other=g.Items.Where(x=>x.IsWinget&&!versionLookups.Contains(x.Target)).Select(x=>x).FirstOrDefault();
        if(local.Count>0||installed.Count>0){
            var bar=Actions();
            if(installed.Count>0)ActionButton("查看已安装记录",()=>OpenEntry(installed.First()),false,bar);
            if(local.Count>0)ActionButton("本机文件  "+local.Count,()=>OpenEntry(local.First()),false,bar);
        }
        var loose=g.Loose.Where(x=>!x.Risk&&x!=website).ToList();
        if(loose.Count>0&&preferred==null)foreach(var e in loose)ItemRow(e);
        var key="more|"+g.Id;
        if(preferred!=null&&!plan.History&&plan.Version==""&&(other!=null||g.Versions.Count>1||preferred.Items.Count>1||loose.Count>0||sites.Count>0)){
            bool expand=opened.Contains(key);
            string label="其他来源与版本"+(sites.Count>0?"  ·  含 "+sites.Count+" 条待核实线索":"");
            ActionButton(expand?"收起其他来源与版本  ▴":label+"  ▾",()=>{
                if(!opened.Add(key))opened.Remove(key);
                Draw(Current);
            });
            if(!expand){
                if(providers.Any(x=>x.Value=="请求受限"||x.Value=="暂不可用"||x.Value=="超时"))Text("部分来源未完成，请展开查看检索详情。",12,"#995611",false,8);
                return;
            }
        }
        if(other!=null&&!cancel.IsCancellationRequested)
            ActionButton("查询此应用的 WinGet 历史版本",()=>{VersionLookup(other);UpdateStatus();Draw(Current);});
        if(sites.Count>0){
            var risk=Card("#FFF7E9","#F4DFC0",12);
            var title=Label("第三方线索   "+sites.Count+" 条    ·    可能被重新打包，请核对来源",12,"#915110",true);
            risk.Children.Add(title);
            foreach(var site in sites.Take(moreSites?sites.Count:2))ItemRow(site,risk);
            if(sites.Count>2)ActionButton(moreSites?"收起其他线索":"另有 "+(sites.Count-2)+" 条，展开查看",()=>{moreSites=!moreSites;Draw(Current);},false,risk);
        }
        if(g.Versions.Count>0&&(preferred==null||g.Versions.Count>1||preferred.Items.Count>1||plan.History||plan.Version!="")){
            Text("版本记录   "+g.Versions.Count,16,"#1B3352",true,15);
            Text("按当前来源比对，旧版可能缺少安全更新。展开可查看同版各来源。",12,"#647690",false,3);
            foreach(var line in g.Versions.Take(displayCount))DrawVersion(g,line);
            if(g.Versions.Count>displayCount)ActionButton("继续查看  ·  剩余 "+(g.Versions.Count-displayCount)+" 个版本",()=>{displayCount+=30;Draw(Current);});
        }
        if(loose.Count>0&&preferred!=null){Heading("其他来源与文件","");foreach(var e in loose)ItemRow(e);}
        if(providers.Count>0){
            Line();Text("本次检索",13,"#294563",true,9);
            Text(String.Join("     ·     ",providers.Select(x=>x.Key+" "+x.Value)),12,"#62748B",false,6);
        }
    }
}
}
