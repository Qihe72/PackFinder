using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.Threading;

namespace PackFinder {
public enum SignatureStatus {
    Unknown = 0,
    Valid = 1,
    Unsigned = 2,
    Invalid = 3,
    Unsupported = 4
}
public enum RiskLevel {
    None = 0,
    Info = 1,
    Warning = 2,
    High = 3,
    Blocked = 4
}
public enum RiskCode {
    None,
    HashMismatch,
    SignatureInvalid,
    SuspiciousSmallWrapper,
    OfficialBootstrapper,
    UnknownSource,
    UnsignedPackage,
    SignatureUnknown,
    SignatureUnsupported,
    RevocationNotChecked,
    HighRiskChannel,
    FolderOnlyMatch,
    PublisherMismatch
}
public sealed class SignatureVerdict {
    public SignatureStatus Status { get; set; }
    public int? RawCode { get; set; }
    public bool RevocationChecked { get; set; }
    public string SignerName { get; set; }
    public bool PublisherMatched { get; set; }
    public string Reason { get; set; }
    public string DisplayText { get; set; }
}
public sealed class RiskInput {
    public string FileName { get; set; }
    public string OriginalFilename { get; set; }
    public long Bytes { get; set; }
    public string Platform { get; set; }
    public string SourceType { get; set; }
    public string Channel { get; set; }
    public bool IsRiskySource { get; set; }
    public bool IsTrustedSource { get; set; }
    public bool FolderOnly { get; set; }
    public string ComputedSha256 { get; set; }
    public string ExpectedPublisher { get; set; }
    public string ExpectedSha256 { get; set; }
    public bool PublisherMatched { get; set; }
    public SignatureVerdict Signature { get; set; }
}
public sealed class RiskVerdict {
    public RiskLevel Level { get; set; }
    public List<RiskCode> Codes { get; set; }
    public bool AllowPrimaryAction { get; set; }
    public bool HashConflict { get; set; }
    public string Summary { get; set; }
    public string VirusTotalUrl { get; set; }
    public RiskVerdict() { Codes = new List<RiskCode>(); }
}
public static class VerificationPolicy {
    static readonly Regex Sha256Regex = new Regex(@"\A[0-9a-fA-F]{64}\z", RegexOptions.Compiled);
    static readonly Regex WrapperNameRegex = new Regex(
        @"(?i)(下载器|高速下载|安装助手|downloader|websetup|webinstall|stub|bootstrapper|installer_loader|_setup_)",
        RegexOptions.Compiled);
    const long SmallExeMaxBytes = 5L * 1024L * 1024L;
    const long TinyExeBytes = 1024L * 1024L;

    public static string NormalizeSha256(string sha256) {
        if (String.IsNullOrWhiteSpace(sha256)) return null;
        string s = sha256;
        return Sha256Regex.IsMatch(s) ? s.ToLowerInvariant() : null;
    }
    // Extract CN (fallback O) from an X.500 subject DN without executing regex backtracking.
    public static string ParseCertificateCn(string subject) {
        if (String.IsNullOrWhiteSpace(subject)) return "";
        string cn = ExtractDnValue(subject, "CN");
        if (!String.IsNullOrEmpty(cn)) return cn;
        return ExtractDnValue(subject, "O");
    }
    static string ExtractDnValue(string dn, string key) {
        int i = 0, len = dn.Length;
        while (i < len) {
            while (i < len && (dn[i] == ' ' || dn[i] == ',' || dn[i] == ';')) i++;
            int keyStart = i;
            while (i < len && dn[i] != '=' && dn[i] != ',') i++;
            if (i >= len || dn[i] != '=') break;
            string currentKey = dn.Substring(keyStart, i - keyStart).Trim();
            i++; // skip '='
            while (i < len && dn[i] == ' ') i++;
            var sb = new StringBuilder();
            if (i < len && dn[i] == '"') {
                i++;
                while (i < len) {
                    char ch = dn[i++];
                    if (ch == '"') {
                        if (i < len && dn[i] == '"') { sb.Append('"'); i++; }
                        else break;
                    } else sb.Append(ch);
                }
            } else {
                while (i < len && dn[i] != ',' && dn[i] != ';') sb.Append(dn[i++]);
            }
            if (String.Equals(currentKey, key, StringComparison.OrdinalIgnoreCase))
                return sb.ToString().Trim();
        }
        return "";
    }
    static string NormalizeOrg(string s) {
        if (String.IsNullOrWhiteSpace(s)) return "";
        return Regex.Replace(s.Trim().ToLowerInvariant(), @"[\s,.\-_'""]+", " ").Trim();
    }
    // Conservative exact normalized publisher match; rejects loose substrings like "Google" inside "Fake Google Ltd".
    public static bool MatchesPublisher(string signerSubjectOrName, string expectedPublisher) {
        if (String.IsNullOrWhiteSpace(signerSubjectOrName) || String.IsNullOrWhiteSpace(expectedPublisher)) return false;
        string parsed = signerSubjectOrName.IndexOf('=') >= 0 ? ParseCertificateCn(signerSubjectOrName) : signerSubjectOrName;
        string a = NormalizeOrg(parsed);
        string b = NormalizeOrg(expectedPublisher);
        return a.Length > 0 && String.Equals(a, b, StringComparison.Ordinal);
    }
    // Pure helper: strict 64-hex SHA-256 only. No network, no upload.
    public static string BuildVirusTotalReportUrl(string sha256) {
        string hex = NormalizeSha256(sha256);
        if (hex == null) return null;
        return "https://www.virustotal.com/gui/file/" + hex;
    }
    static SignatureVerdict MakeInvalid(int rawCode, string reason, string hex, string offlineHint) {
        return new SignatureVerdict {
            Status = SignatureStatus.Invalid,
            RawCode = rawCode,
            RevocationChecked = false,
            Reason = reason,
            DisplayText = "无效 · " + reason + " · " + hex + offlineHint
        };
    }
    static SignatureVerdict MakeUnknown(int rawCode, string reason, string hex, string offlineHint) {
        return new SignatureVerdict {
            Status = SignatureStatus.Unknown,
            RawCode = rawCode,
            RevocationChecked = false,
            Reason = reason,
            DisplayText = "未知 · " + reason + " · " + hex + offlineHint
        };
    }
    public static SignatureVerdict MapWinVerifyTrust(string platform, int rawCode, bool revocationFlagEnabled) {
        if (platform != "Windows") {
            return new SignatureVerdict {
                Status = SignatureStatus.Unsupported,
                RawCode = null,
                RevocationChecked = false,
                Reason = "非 Windows 可执行/安装格式",
                DisplayText = "不支持 · 未检查此格式的数字签名"
            };
        }
        uint code = (uint)rawCode;
        string hex = "0x" + code.ToString("X8");
        string offlineHint = revocationFlagEnabled ? "" : " · 未联网检查吊销状态";
        // Per WinVerifyTrust docs, strictly compare against 0 (ERROR_SUCCESS); never use SUCCEEDED().
        if (rawCode == 0) {
            return new SignatureVerdict {
                Status = SignatureStatus.Valid,
                RawCode = rawCode,
                RevocationChecked = false,
                Reason = "本机离线签名校验通过",
                DisplayText = "Windows 本机签名验证通过" + offlineHint
            };
        }
        switch (code) {
            case 0x800B0100: // TRUST_E_NOSIGNATURE
                return new SignatureVerdict {
                    Status = SignatureStatus.Unsigned,
                    RawCode = rawCode,
                    RevocationChecked = false,
                    Reason = "未发现数字签名",
                    DisplayText = "未发现可验证的签名，请核对来源"
                };
            case 0x80096010: // TRUST_E_BAD_DIGEST
                return MakeInvalid(rawCode, "文件摘要与签名不符（可能已损坏或被篡改）", hex, offlineHint);
            case 0x800B010C: // CERT_E_REVOKED
                return MakeInvalid(rawCode, "签名证书已被吊销（本机缓存/策略命中）", hex, "");
            case 0x800B0111: // TRUST_E_EXPLICIT_DISTRUST
                return MakeInvalid(rawCode, "签名证书被显式设为不信任", hex, offlineHint);
            case 0x800B0004: // TRUST_E_SUBJECT_NOT_TRUSTED
                return MakeInvalid(rawCode, "签名主体不被本机信任", hex, offlineHint);
            case 0x800B0101: // CERT_E_EXPIRED
                return MakeInvalid(rawCode, "签名证书已过期或缺少有效时间戳", hex, offlineHint);
            case 0x800B0109: // CERT_E_UNTRUSTEDROOT
                return MakeInvalid(rawCode, "根证书不受信任（可能是自签或伪造）", hex, offlineHint);
            case 0x800B0001: // TRUST_E_PROVIDER_UNKNOWN
            case 0x800B0002: // TRUST_E_ACTION_UNKNOWN
            case 0x800B0003: // TRUST_E_SUBJECT_FORM_UNKNOWN
                return new SignatureVerdict {
                    Status = SignatureStatus.Unsupported,
                    RawCode = rawCode,
                    RevocationChecked = false,
                    Reason = "系统不支持验证此文件形式",
                    DisplayText = "不支持 · 无法检查此格式的数字签名 · " + hex
                };
            case 0x800B010A: // CERT_E_CHAINING
                return MakeUnknown(rawCode, "证书链不完整（离线环境可能缺少中间证书）", hex, offlineHint);
            case 0x80092026: // CRYPT_E_SECURITY_SETTINGS
                return MakeUnknown(rawCode, "受本机安全策略限制，无法完成信任判定", hex, offlineHint);
            case 0x80092003: // CRYPT_E_FILE_ERROR
                return MakeUnknown(rawCode, "读取或解析待验签文件失败", hex, offlineHint);
            case 0x80092012: // CRYPT_E_NO_REVOCATION_CHECK
            case 0x80092013: // CRYPT_E_REVOCATION_OFFLINE
            case 0x800B010E: // CERT_E_REVOCATION_FAILURE
                return MakeUnknown(rawCode, "吊销状态离线不可查", hex, offlineHint);
            default:
                return MakeUnknown(rawCode, "签名信任信息不完整或验证受阻", hex, offlineHint);
        }
    }
    static void Raise(RiskVerdict v, RiskLevel level) {
        if (level > v.Level) v.Level = level;
    }
    public static RiskVerdict EvaluateRisk(RiskInput input) {
        if (input == null) throw new ArgumentNullException("input");
        var v = new RiskVerdict {
            Level = RiskLevel.None,
            AllowPrimaryAction = true,
            VirusTotalUrl = BuildVirusTotalReportUrl(input.ComputedSha256)
        };
        SignatureVerdict sig = input.Signature;
        SignatureStatus sigStatus = sig != null ? sig.Status : SignatureStatus.Unknown;

        // 1. Highest priority: hash mismatch. SignatureStatus.Valid can NEVER override it.
        string actual = NormalizeSha256(input.ComputedSha256);
        string expected = NormalizeSha256(input.ExpectedSha256);
        if (actual != null && expected != null && !String.Equals(actual, expected, StringComparison.Ordinal)) {
            v.HashConflict = true;
            v.Codes.Add(RiskCode.HashMismatch);
            v.Level = RiskLevel.Blocked;
            v.AllowPrimaryAction = false;
            v.Summary = "严重风险：文件 SHA-256 与参考值不一致，请勿运行。";
            return v;
        }

        if (!String.IsNullOrWhiteSpace(input.ExpectedPublisher) && !input.PublisherMatched) {
            v.Codes.Add(RiskCode.PublisherMismatch);
            v.Level = RiskLevel.Blocked;
            v.AllowPrimaryAction = false;
            v.Summary = "未能确认预期的签名发布者，请返回官网核对。";
            return v;
        }
        // 2. Source trust & match strength
        if (input.FolderOnly) {
            v.Codes.Add(RiskCode.FolderOnlyMatch);
            Raise(v, RiskLevel.Warning);
        }
        if (input.IsRiskySource) {
            bool highChannel = input.Channel == "网盘分享" || input.Channel == "论坛帖子";
            v.Codes.Add(highChannel ? RiskCode.HighRiskChannel : RiskCode.UnknownSource);
            Raise(v, highChannel ? RiskLevel.High : RiskLevel.Warning);
            if (highChannel) v.AllowPrimaryAction = false;
        } else if (!input.IsTrustedSource && input.SourceType == "本地") {
            v.Codes.Add(RiskCode.UnknownSource);
            Raise(v, RiskLevel.Warning);
        }

        // 3. Signature status (never overrides step 1)
        if (sigStatus == SignatureStatus.Invalid) {
            v.Codes.Add(RiskCode.SignatureInvalid);
            Raise(v, RiskLevel.High);
            v.AllowPrimaryAction = false;
        } else if (sigStatus == SignatureStatus.Unsigned) {
            v.Codes.Add(RiskCode.UnsignedPackage);
            Raise(v, input.IsTrustedSource ? RiskLevel.Info : RiskLevel.Warning);
        } else if (sigStatus == SignatureStatus.Unknown) {
            v.Codes.Add(RiskCode.SignatureUnknown);
            Raise(v, RiskLevel.Warning);
        } else if (sigStatus == SignatureStatus.Unsupported) {
            v.Codes.Add(RiskCode.SignatureUnsupported);
            Raise(v, RiskLevel.Info);
        }

        if (sigStatus == SignatureStatus.Valid && sig != null && !sig.RevocationChecked) {
            v.Codes.Add(RiskCode.RevocationNotChecked);
            Raise(v, RiskLevel.Info);
        }

        // 4. Distinguish legitimate official bootstrapper vs suspicious small wrapper/downloader.
        // Only trigger SuspiciousSmallWrapper when wrapper/downloader naming matches (avoid false positives on small portable tools like 7zr.exe or PackFinder.exe).
        string nameProbe = (input.FileName ?? "") + " " + (input.OriginalFilename ?? "");
        bool isExe = (input.FileName ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        bool nameLooksWrapper = WrapperNameRegex.IsMatch(nameProbe);
        bool isSmallExe = isExe && input.Bytes > 0 && input.Bytes <= SmallExeMaxBytes;
        bool isTinySetup = isExe && input.Bytes > 0 && input.Bytes <= TinyExeBytes &&
            Regex.IsMatch(nameProbe, @"(?i)(setup|install|安装)");
        bool hashExactMatch = actual != null && expected != null && String.Equals(actual, expected, StringComparison.Ordinal);

        if (isSmallExe && (nameLooksWrapper || isTinySetup)) {
            bool officialProven = sigStatus == SignatureStatus.Valid &&
                !input.IsRiskySource &&
                input.IsTrustedSource && (hashExactMatch || input.PublisherMatched);
            if (officialProven) {
                v.Codes.Add(RiskCode.OfficialBootstrapper);
                Raise(v, RiskLevel.Info);
            } else {
                v.Codes.Add(RiskCode.SuspiciousSmallWrapper);
                Raise(v, RiskLevel.High);
                v.AllowPrimaryAction = false;
            }
        }

        // 5. Summary message
        if (v.Codes.Contains(RiskCode.SignatureInvalid))
            v.Summary = "高风险：数字签名无效或已吊销，请勿直接运行。";
        else if (v.Codes.Contains(RiskCode.SuspiciousSmallWrapper))
            v.Summary = "高风险：疑似小型下载器/捆绑包装器（体积偏小且未同时满足可信来源与有效官方签名）。如确认为官方在线引导器，请对照官网发布者与 SHA-256。";
        else if (v.Codes.Contains(RiskCode.HighRiskChannel))
            v.Summary = "高风险：来源为网盘/论坛线索，文件可能被重新打包。";
        else if (v.Codes.Contains(RiskCode.OfficialBootstrapper))
            v.Summary = "提示：可能是联网安装器，安装时可能继续下载文件。";
        else if (v.Codes.Contains(RiskCode.UnknownSource))
            v.Summary = "下载来源未核实，请独立核对发布者与官方 SHA-256。";
        else if (v.Codes.Contains(RiskCode.UnsignedPackage))
            v.Summary = "未发现可验证的签名，请核对官方 SHA-256。";
        else if (v.Codes.Contains(RiskCode.SignatureUnknown))
            v.Summary = "待核实：本机无法完整确认签名状态，请结合来源与官方校验值判断。";
        else if (v.Codes.Contains(RiskCode.RevocationNotChecked))
            v.Summary = "本机签名验证通过，但未联网检查吊销状态。";
        else
            v.Summary = "未发现明显风险；非 Windows 格式或未校验项请自行核对官方来源。";

        return v;
    }
}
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
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct CatalogPath {
        public uint size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string path;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct CatalogTrust {
        public uint size,version;
        public string catalog,tag,path;
        public IntPtr file,hash;
        public uint count;
        public IntPtr context,admin;
    }
    [DllImport("wintrust.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool CryptCATAdminAcquireContext2(out IntPtr admin,IntPtr subsystem,string algorithm,IntPtr policy,uint flags);
    [DllImport("wintrust.dll")]
    static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin,IntPtr file,ref uint count,[Out]byte[] bytes,uint flags);
    [DllImport("wintrust.dll")]
    static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr admin,byte[] bytes,uint count,uint flags,IntPtr previous);
    [DllImport("wintrust.dll")]
    static extern bool CryptCATCatalogInfoFromContext(IntPtr catalog,ref CatalogPath info,uint flags);
    [DllImport("wintrust.dll")]
    static extern bool CryptCATAdminReleaseCatalogContext(IntPtr admin,IntPtr catalog,uint flags);
    [DllImport("wintrust.dll")]
    static extern bool CryptCATAdminReleaseContext(IntPtr admin,uint flags);
    // A catalog lookup alone is insufficient. Ask Windows to validate membership and trust.
    static bool ValidCatalog(string path,IntPtr file,Guid action){
        IntPtr admin=IntPtr.Zero,cat=IntPtr.Zero,mem=IntPtr.Zero;
        bool initialized=false;
        try{
            if(!CryptCATAdminAcquireContext2(out admin,IntPtr.Zero,"SHA256",IntPtr.Zero,0))return false;
            uint n=32;var hash=new byte[n];
            if(!CryptCATAdminCalcHashFromFileHandle2(admin,file,ref n,hash,0)||n!=32)return false;
            cat=CryptCATAdminEnumCatalogFromHash(admin,hash,n,0,IntPtr.Zero);
            if(cat==IntPtr.Zero)return false;
            var cp=new CatalogPath{size=(uint)Marshal.SizeOf(typeof(CatalogPath))};
            if(!CryptCATCatalogInfoFromContext(cat,ref cp,0))return false;
            var item=new CatalogTrust{size=(uint)Marshal.SizeOf(typeof(CatalogTrust)),catalog=cp.path,
                tag=BitConverter.ToString(hash).Replace("-",""),path=path,file=file,admin=admin};
            mem=Marshal.AllocHGlobal((int)item.size);
            Marshal.StructureToPtr(item,mem,false);initialized=true;
            var td=new TrustData{size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=2,info=mem,flags=0x1010};
            return WinVerifyTrust(new IntPtr(-1),ref action,ref td)==0;
        }catch(EntryPointNotFoundException){return false;}
        finally{
            if(initialized)Marshal.DestroyStructure(mem,typeof(CatalogTrust));
            if(mem!=IntPtr.Zero)Marshal.FreeHGlobal(mem);
            if(cat!=IntPtr.Zero)CryptCATAdminReleaseCatalogContext(admin,cat,0);
            if(admin!=IntPtr.Zero)CryptCATAdminReleaseContext(admin,0);
        }
    }
    // Strict: only valid 64-char hex SHA-256 produces a report URL.
    internal static string ReportUrl(string digest){
        // Preserve existing contract: reject whitespace/newlines instead of trimming.
        if(!Regex.IsMatch(digest??"", @"\A[0-9a-fA-F]{64}\z"))return null;
        return VerificationPolicy.BuildVirusTotalReportUrl(digest);
    }
    static SignatureVerdict CheckSignature(string path,FileStream stream,string name){
        string os=Platform(name??path);
        if(os!="Windows")return VerificationPolicy.MapWinVerifyTrust(os,0,false);
        var file=new TrustFile{size=(uint)Marshal.SizeOf(typeof(TrustFile))};
        IntPtr info=IntPtr.Zero;
        try{
            file.handle=stream.SafeFileHandle.DangerousGetHandle();
            file.path=Marshal.StringToCoTaskMemUni(path);
            info=Marshal.AllocHGlobal((int)file.size);
            Marshal.StructureToPtr(file,info,false);
            var data=new TrustData{size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,info=info,flags=0x1010};
            var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            int code=WinVerifyTrust(new IntPtr(-1),ref action,ref data);
            var verdict=VerificationPolicy.MapWinVerifyTrust(os,code,false);
            if(verdict.Status==SignatureStatus.Unsigned&&ValidCatalog(path,file.handle,action)){
                verdict=VerificationPolicy.MapWinVerifyTrust(os,0,false);
                verdict.DisplayText="Windows 目录签名验证通过 · 未联网检查吊销状态";
                return verdict;
            }
            // Only extract signer identity after WinVerifyTrust confirms the signature is valid.
            if(verdict.Status==SignatureStatus.Valid){
                X509Certificate cert=null;
                try{
                    cert=X509Certificate.CreateFromSignedFile(path);
                    verdict.SignerName=Trim(VerificationPolicy.ParseCertificateCn(cert.Subject));
                }catch(Exception){/* Keep Valid verdict even if subject extraction fails. */}
                finally{if(cert!=null)cert.Reset();}
            }
            return verdict;
        }catch(Exception){
            return new SignatureVerdict{
                Status=SignatureStatus.Unknown,
                RawCode=null,
                RevocationChecked=false,
                Reason="系统无法检查数字签名",
                DisplayText="未知 · 系统无法检查数字签名"
            };
        }finally{
            Marshal.FreeCoTaskMem(file.path);
            Marshal.FreeHGlobal(info);
        }
    }
    internal static void Verify(Entry e,CancellationToken token,string name=null){
        string computed;
        long bytes=0;
        SignatureVerdict sig;
        // Keep a read-only file lock across hashing, verification and signer extraction.
        using(var f=File.OpenRead(e.Target))
        using(var hash=SHA256.Create()){
            bytes=f.Length;
            byte[] data=new byte[262144];int n;
            while((n=f.Read(data,0,data.Length))>0){
                token.ThrowIfCancellationRequested();
                hash.TransformBlock(data,0,n,data,0);
            }
            hash.TransformFinalBlock(data,0,0);
            token.ThrowIfCancellationRequested();
            computed=BitConverter.ToString(hash.Hash).Replace("-","").ToLowerInvariant();
            f.Position=0;
            sig=CheckSignature(e.Target,f,name);
        }
        token.ThrowIfCancellationRequested();
        e.Bytes=bytes;
        // Only compare against an explicit trusted ExpectedPublisher, NEVER against forgeable file metadata (e.Vendor).
        bool publisherMatched=sig.Status==SignatureStatus.Valid&&
            VerificationPolicy.MatchesPublisher(sig.SignerName,e.ExpectedPublisher);
        sig.PublisherMatched=publisherMatched;
        e.SignatureInfo=sig;
        e.Signature=sig.DisplayText;
        e.Hash=computed;
        e.RiskInfo=VerificationPolicy.EvaluateRisk(new RiskInput{
            FileName=String.IsNullOrEmpty(e.Name)?Path.GetFileName(e.Target):e.Name,
            OriginalFilename=e.Extra,
            Bytes=e.Bytes>0?e.Bytes:bytes,
            Platform=Platform(name??e.Target),
            SourceType=e.Type??"本地",
            Channel=e.Channel,
            IsRiskySource=e.Risk,
            IsTrustedSource=!e.Risk&&(e.Source=="官网"||e.IsWinget||e.Channel=="GitHub"),
            FolderOnly=e.FolderOnly,
            ComputedSha256=computed,
            ExpectedSha256=e.ExpectedHash,ExpectedPublisher=e.ExpectedPublisher,
            PublisherMatched=publisherMatched,
            Signature=sig
        });
    }
}
}
