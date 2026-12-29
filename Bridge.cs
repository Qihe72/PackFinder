using System;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace PackFinder {
internal static class Bridge {
    internal const string Origin="chrome-extension://angjajjdcefcgnpjjckhpdmcblmhmnab/";
    const string Host="com.qihe.packfinder";
    const string Config=@"Software\PackFinder\Browser";
    static readonly string[] Roots={@"Software\Google\Chrome\NativeMessagingHosts\",@"Software\Microsoft\Edge\NativeMessagingHosts\"};
    static string Exe{get{return Assembly.GetExecutingAssembly().Location;}}
    static string Manifest{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PackFinder",Host+".json");}}
    internal static bool Enabled{
        get{using(var key=Registry.CurrentUser.OpenSubKey(Config))return key!=null&&File.Exists(Manifest)&&String.Equals(Exe,key.GetValue("App") as string,StringComparison.OrdinalIgnoreCase);}
    }
    internal static void Configure(bool enable){
        if(enable){
            Directory.CreateDirectory(Path.GetDirectoryName(Manifest));
            var data=new {name=Host,description="PackFinder",path=Exe,type="stdio",allowed_origins=new[]{Origin}};
            File.WriteAllText(Manifest,new JavaScriptSerializer().Serialize(data),new UTF8Encoding(false));
            foreach(var root in Roots)using(var k=Registry.CurrentUser.CreateSubKey(root+Host))k.SetValue("",Manifest);
            using(var k=Registry.CurrentUser.CreateSubKey(Config))k.SetValue("App",Exe);
        }else if(Enabled){
            foreach(var root in Roots)using(var k=Registry.CurrentUser.OpenSubKey(root+Host,true))
                if(k!=null&&String.Equals(k.GetValue("") as string,Manifest,StringComparison.OrdinalIgnoreCase))k.DeleteValue("",false);
            using(var k=Registry.CurrentUser.OpenSubKey(Config,true)){k.DeleteValue("App",false);k.DeleteValue("Pipe",false);}
            File.Delete(Manifest);
        }
    }
    internal static string Read(Stream input){
        using(var reader=new BinaryReader(input,Encoding.UTF8,true)){
            int size=reader.ReadInt32();
            if(size<1||size>65536)throw new InvalidDataException();
            var b=reader.ReadBytes(size);
            if(b.Length!=size)throw new EndOfStreamException();
            var obj=new JavaScriptSerializer{RecursionLimit=3}.Deserialize<System.Collections.Generic.Dictionary<string,string>>(Encoding.UTF8.GetString(b));
            var uri=DirectLink.Parse(obj["url"]);
            if(uri==null)throw new InvalidDataException();
            return uri.AbsoluteUri;
        }
    }
    internal static void Forward(string origin){
        bool ok=false;
        try{
            if(origin!=Origin||!Enabled)return;
            var url=Read(Console.OpenStandardInput());
            string id;
            using(var k=Registry.CurrentUser.OpenSubKey(Config))id=k.GetValue("Pipe") as string;
            ok=Send(id,url);
        }catch(Exception){}
        finally{
            try{
                byte[] b=Encoding.UTF8.GetBytes(ok?"{\"ok\":true}":"{\"ok\":false}");
                var w=new BinaryWriter(Console.OpenStandardOutput());w.Write(b.Length);w.Write(b);w.Flush();
            }catch(IOException){}
        }
    }
    internal static bool Send(string id,string url){
            Guid guid;
            if(!Guid.TryParseExact(id,"N",out guid))return false;
            using(var pipe=new NamedPipeClientStream(".","PackFinder-"+id,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
                pipe.Connect(1400);
                var data=Encoding.UTF8.GetBytes(url);
                var w=new BinaryWriter(pipe);w.Write(data.Length);w.Write(data);w.Flush();
                var ans=new byte[1];var pending=pipe.ReadAsync(ans,0,1);
                return pending.Wait(2500)&&pending.Result==1&&ans[0]==1;
            }
    }
    internal static async Task Listen(Func<string,bool> accept,CancellationToken ct,string testId=null){
        string id=testId??Guid.NewGuid().ToString("N");
        var security=new PipeSecurity();
        security.SetAccessRuleProtection(true,false);
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
        while(!ct.IsCancellationRequested){
            using(var pipe=new NamedPipeServerStream("PackFinder-"+id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,8192,8192,security))
            using(ct.Register(()=>pipe.Dispose())){
                if(testId==null){
                if(!Enabled)return;
                using(var k=Registry.CurrentUser.OpenSubKey(Config,true))k.SetValue("Pipe",id);
                }
                try{
                    await pipe.WaitForConnectionAsync(ct);
                    using(var timeout=new CancellationTokenSource(3000))
                    using(timeout.Token.Register(()=>pipe.Dispose())){
                        string raw=await Task.Run(()=>{
                            var reader=new BinaryReader(pipe);int count=reader.ReadInt32();
                            if(count<1||count>32768)return null;
                            var data=reader.ReadBytes(count);
                            return data.Length==count?Encoding.UTF8.GetString(data):null;
                        });
                        bool ok=!ct.IsCancellationRequested&&DirectLink.Parse(raw)!=null&&accept(raw);
                        pipe.WriteByte((byte)(ok?1:0));pipe.Flush();
                    }
                }catch(IOException){}catch(ObjectDisposedException){}catch(OperationCanceledException){}
            }
        }
    }
}
public partial class Shell {
    CancellationTokenSource browserStop;
    Action<string> receiveLink;
    bool receiving;
    async void StartBridge(){
        var b=Get<Button>("Bridge");
        try{
            if(!Bridge.Enabled)return;
            browserStop=new CancellationTokenSource();
            b.Content="接入已开启";
            await Bridge.Listen(url=>{
                if(!Online||exiting||!Win.IsVisible||receiving)return false;
                Win.Dispatcher.BeginInvoke(new Action(()=>{
                    if(Win.WindowState==WindowState.Minimized)Win.WindowState=WindowState.Normal;
                    Win.Activate();
                    if(receiveLink!=null)receiveLink(url);
                    else DirectDialog(url,true);
                }));
                return true;
            },browserStop.Token);
        }catch(Exception){status.Text="浏览器连接不可用，可改用粘贴链接。";}
        finally{b.Content="浏览器接入";}
    }
    void SetupBridge(){
        Get<Button>("Bridge").Click+=(s,e)=>{
            try{
                bool on=Bridge.Enabled;
                if(!Confirm(on?"关闭右键接入并移除当前用户的寻包浏览器注册？":"允许寻包扩展通过 Chrome / Edge 把选中的链接发给此程序？\n\n在扩展中开启「自动识别安装包」后，到官网直接点下载即可。\n\n仅注册当前用户的本机消息接收程序。请保持寻包打开，移动程序后需要重新接入。再次点击可关闭。"))return;
                if(browserStop!=null)browserStop.Cancel();
                Bridge.Configure(!on);
                if(!on)StartBridge();
            }catch(Exception){MessageBox.Show(Win,"接入失败，仍可使用粘贴链接。","寻包");}
        };
        Win.Loaded+=(s,e)=>StartBridge();
        Win.Closed+=(s,e)=>{if(browserStop!=null)browserStop.Cancel();};
    }
}
}
