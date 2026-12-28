using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Threading;

namespace PackFinder {
// None of these operations executes the installer or extracts files to disk.
internal static class PackageInspector {
    public static string Platform(string path){
        string ext=Path.GetExtension(path??"").ToLowerInvariant();
        if(Regex.IsMatch(ext,@"^\.(apk|xapk|apks|apkm|aab)$"))return "Android";
        if(ext==".ipa")return "iOS";
        return Regex.IsMatch(ext,@"^\.(exe|msi|msp|msix|appx|msixbundle|appxbundle|msu|cab)$")?"Windows":"未知";
    }
    static string Trim(string s){
        s=Regex.Replace(s??"", @"[\x00-\x1f\u202a-\u202e\u2066-\u2069]"," ").Trim();
        return s.Length>260?s.Substring(0,260):s;
    }
    static string Plist(XElement dict,string key){
        var node=dict.Elements("key").FirstOrDefault(x=>x.Value==key);
        return node==null?"":node.ElementsAfterSelf().Take(1).Where(x=>x.Name=="string").Select(x=>x.Value).FirstOrDefault()??"";
    }
    static void ZipMeta(Entry e,bool ios){
        using(var f=File.OpenRead(e.Target))
        using(var zip=new ZipArchive(f,ZipArchiveMode.Read)){
            var doc=ios?zip.Entries.FirstOrDefault(x=>Regex.IsMatch(x.FullName,@"^Payload/[^/]+\.app/Info\.plist$")):
                zip.GetEntry("AppxManifest.xml")??zip.GetEntry("AppxMetadata/AppxBundleManifest.xml");
            if(doc==null||doc.Length<4||doc.Length>(1<<20))return;
            using(var stream=doc.Open())
            using(var r=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Ignore,XmlResolver=null,MaxCharactersInDocument=1<<20})){
                var root=XDocument.Load(r).Root;
                if(ios){
                    var dict=root.Element("dict");
                    if(dict==null)return;
                    e.Product=Plist(dict,"CFBundleDisplayName");
                    if(e.Product=="")e.Product=Plist(dict,"CFBundleName");
                    e.Package=Plist(dict,"CFBundleIdentifier");
                    e.Version=Plist(dict,"CFBundleShortVersionString");
                }else{
                    var id=root.Elements().FirstOrDefault(x=>x.Name.LocalName=="Identity");
                    if(id==null)return;
                    e.Package=(string)id.Attribute("Name");
                    e.Version=(string)id.Attribute("Version");
                    e.Vendor=(string)id.Attribute("Publisher");
                    e.Product=root.Descendants().Where(x=>x.Name.LocalName=="DisplayName").Select(x=>x.Value).FirstOrDefault();
                    if((e.Product??"").StartsWith("ms-resource:",StringComparison.OrdinalIgnoreCase))e.Product="";
                }
            }
        }
    }
    [DllImport("msi.dll",CharSet=CharSet.Unicode)]
    static extern uint MsiOpenDatabaseW(string name,IntPtr readOnly,out uint db);
    [DllImport("msi.dll",CharSet=CharSet.Unicode)]
    static extern uint MsiDatabaseOpenViewW(uint db,string sql,out uint view);
    [DllImport("msi.dll")]static extern uint MsiViewExecute(uint view,uint record);
    [DllImport("msi.dll")]static extern uint MsiViewFetch(uint view,out uint record);
    [DllImport("msi.dll",CharSet=CharSet.Unicode)]static extern uint MsiRecordGetStringW(uint record,uint field,StringBuilder result,ref uint length);
    [DllImport("msi.dll")]static extern uint MsiCloseHandle(uint handle);
    static string Property(uint db,string key){
        uint view=0,record=0,length=512;
        try{
            if(MsiDatabaseOpenViewW(db,"SELECT `Value` FROM `Property` WHERE `Property` = '"+key+"'",out view)!=0||
                MsiViewExecute(view,0)!=0||MsiViewFetch(view,out record)!=0)return "";
            var s=new StringBuilder(513);
            return MsiRecordGetStringW(record,1,s,ref length)==0?s.ToString():"";
        }finally{if(record!=0)MsiCloseHandle(record);if(view!=0)MsiCloseHandle(view);}
    }
    static void Msi(Entry e){
        uint db;
        if(MsiOpenDatabaseW(e.Target,IntPtr.Zero,out db)!=0)return;
        try{
            e.Product=Property(db,"ProductName");e.Version=Property(db,"ProductVersion");
            e.Vendor=Property(db,"Manufacturer");e.Package=Property(db,"ProductCode");
        }finally{MsiCloseHandle(db);}
    }
    internal static Entry Identify(string path){
        var f=new FileInfo(path);
        if(!f.Exists||f.Length<1)throw new IOException("文件不存在或内容为空，请重新选择。");
        var e=new Entry{Type="本地",Target=f.FullName,Key="l:"+f.FullName,Name=f.Name,Bytes=f.Length};
        string ext=f.Extension.ToLowerInvariant();
        try{
            if(ext==".exe"){
                var m=FileVersionInfo.GetVersionInfo(f.FullName);
                e.Product=m.ProductName;e.Version=m.ProductVersion??m.FileVersion;e.Vendor=m.CompanyName;
                e.Extra=Trim(m.OriginalFilename);
                if(String.IsNullOrWhiteSpace(e.Product))e.Product=m.FileDescription;
            }else if(ext==".apk"){
                var a=ApkInfo.Read(f.FullName);
                if(a!=null){e.Product=a.Fields[0];e.Package=a.Fields[1];e.Version=a.Version;}
            }else if(ext==".msi")Msi(e);
            else if(Regex.IsMatch(ext,@"^\.(?:msix|appx)(?:bundle)?$|^\.ipa$"))ZipMeta(e,ext==".ipa");
        }catch(Exception){/* Preserve filename and hash when metadata is unavailable. */}
        e.Package=Trim(e.Package);e.Product=Trim(e.Product);e.Version=Trim(e.Version);e.Vendor=Trim(e.Vendor);
        var product=Product.Find(e.Package)??Product.Find(e.Product);
        if(product!=null&&e.Product=="")e.Product=product.Display;
        e.Guess=e.Product==""&&e.Package=="";
        e.Note=e.Guess?"未读到应用标识，文件名仅作参考":"读取自文件内的产品信息或应用清单";
        if(e.Version==""){
            e.Version=Releases.FromTitle(f.Name);
            if(e.Version!=""){e.Note+=" · 版本来自文件名";e.ByName=true;}
        }
        return e;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustFile { public uint size;public IntPtr path,handle,subject; }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        public uint size;public IntPtr callback,client;
        public uint ui,checks,choice;public IntPtr info;
        public uint action;public IntPtr state,url;public uint flags,context;public IntPtr settings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
    static string Signature(string path){
        if(Platform(path)!="Windows")return "未知 · 未检查此格式的数字签名";
        var file=new TrustFile{size=(uint)Marshal.SizeOf(typeof(TrustFile))};
        IntPtr info=IntPtr.Zero;
        try{
            file.path=Marshal.StringToCoTaskMemUni(path);
            info=Marshal.AllocHGlobal((int)file.size);
            Marshal.StructureToPtr(file,info,false);
            var data=new TrustData{size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,info=info,flags=0x1010};
            var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            int code=WinVerifyTrust(new IntPtr(-1),ref action,ref data);
            if(code==0)return "Windows 本机签名验证通过 · 未联网检查吊销状态";
            if((uint)code==0x800B0100)return "未发现可验证的签名，请核对来源";
            return "未通过本机验证或信任信息不完整 · 0x"+code.ToString("X8");
        }catch(Exception){return "未知 · 系统无法检查数字签名";}
        finally{Marshal.FreeCoTaskMem(file.path);Marshal.FreeHGlobal(info);}
    }
    internal static void Verify(Entry e,CancellationToken token){
        using(var f=File.OpenRead(e.Target))
        using(var hash=SHA256.Create()){
            byte[] data=new byte[262144];int n;
            while((n=f.Read(data,0,data.Length))>0){
                token.ThrowIfCancellationRequested();
                hash.TransformBlock(data,0,n,data,0);
            }
            hash.TransformFinalBlock(data,0,0);
            token.ThrowIfCancellationRequested();
            e.Signature=Signature(e.Target);
            e.Hash=BitConverter.ToString(hash.Hash).Replace("-","").ToLowerInvariant();
        }
    }
}
}
