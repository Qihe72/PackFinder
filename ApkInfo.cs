using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Linq;
using System.Collections.Generic;

namespace PackFinder {
// Read only the manifest and, if needed, the application label's string resource.
// All offsets are relative to a bounded resource chunk. No extraction or execution.
internal sealed class ApkInfo {
    string package="",label="",alias="";
    internal string Version="";
    int labelId;
    internal string[] Fields {get{return new[]{label,package,alias};}}
    internal string Title {get{return String.Join(" · ",Fields.Take(2).Where(x=>x!="").Distinct());}}
    static readonly Dictionary<string,string> Known=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"com.tencent.mm","微信"},{"com.tencent.mobileqq","QQ"},{"com.tencent.wework","企业微信"},
        {"com.tencent.wemeet","腾讯会议"},{"com.tencent.mtt","QQ浏览器"},{"com.tencent.qqmusic","QQ音乐"},
        {"com.alibaba.android.rimet","钉钉"},{"com.ss.android.lark","飞书"},{"com.baidu.netdisk","百度网盘"},
        {"com.android.chrome","Chrome"},{"org.mozilla.firefox","Firefox"},{"org.telegram.messenger","Telegram"},
        {"cn.packfinder.packfinder","寻包"},{"com.beemdevelopment.aegis","Aegis"}
    };
    static byte[] Extract(ZipArchive zip,string name,int max){
        var entry=zip.GetEntry(name);
        if(entry==null||entry.Length<8||entry.Length>max)return null;
        var b=new byte[(int)entry.Length];
        using(var s=entry.Open()){
            for(int n=0;n<b.Length;){
                int count=s.Read(b,n,b.Length-n);
                if(count==0)throw new InvalidDataException();
                n+=count;
            }
        }
        return b;
    }
    internal static ApkInfo Read(string path){
        var info=new ApkInfo();
        try{
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var zip=new ZipArchive(f,ZipArchiveMode.Read)){
                var xml=Extract(zip,"AndroidManifest.xml",2<<20);
                if(xml==null)return null;
                info.Manifest(new Chunk(xml,0,xml.Length));
                if(info.labelId!=0&&info.label==""){
                    var r=Extract(zip,"resources.arsc",16<<20);
                    if(r!=null)info.Resources(new Chunk(r,0,r.Length));
                }
            }
        }catch(Exception){/* Incomplete or unsupported archives still match by filename. */}
        if(info.package=="" && info.label=="")return null;
        string known;
        if(Known.TryGetValue(info.package,out known)){
            info.alias=known;
            if(info.label=="")info.label=known;
        }
        return info;
    }
    sealed class Chunk {
        readonly byte[] data;readonly int start,size;
        internal readonly int Header,Kind;
        internal Chunk(byte[] bytes,int offset,int limit){
            data=bytes;start=offset;
            if(offset<0||limit-offset<8)throw new InvalidDataException();
            Kind=BitConverter.ToUInt16(data,start);Header=BitConverter.ToUInt16(data,start+2);
            size=BitConverter.ToInt32(data,start+4);
            if(Header<8||size<Header||size>limit-offset)throw new InvalidDataException();
        }
        internal IEnumerable<Chunk> Children(){
            int count=0;
            for(int at=Header;at<size;){
                if(++count>50000)throw new InvalidDataException();
                var child=new Chunk(data,start+at,start+size);
                yield return child;at+=child.size;
            }
        }
        int Pos(int off,int n){
            if(off<0||n<0||off>size-n)throw new InvalidDataException();
            return start+off;
        }
        internal int B(int i){return data[Pos(i,1)];}
        internal int U(int i){return BitConverter.ToUInt16(data,Pos(i,2));}
        internal int I(int i){return BitConverter.ToInt32(data,Pos(i,4));}
        int Len8(ref int p){int n=B(p++);return n<128?n:((n&127)<<8)+B(p++);}
        internal string Str(int idx){
            if(Kind!=1||idx<0||idx>=I(8))return "";
            int p=checked(I(20)+I(checked(Header+idx*4)));
            if((I(16)&256)!=0){
                Len8(ref p);
                int n=Len8(ref p);
                return n>2048?"":Encoding.UTF8.GetString(data,Pos(p,n),n).Trim();
            }
            int chars=U(p);p+=2;
            if(chars>1024)return "";
            return Encoding.Unicode.GetString(data,Pos(p,chars*2),chars*2).Trim();
        }
    }
    void Manifest(Chunk xml){
        if(xml.Kind!=3)return;
        Chunk strings=null;
        foreach(var tag in xml.Children()){
            if(tag.Kind==1)strings=tag;
            if(tag.Kind!=0x102||strings==null)continue;
            int at=tag.Header;
            string element=strings.Str(tag.I(at+4));
            if(element!="manifest"&&element!="application")continue;
            int step=tag.U(at+10),count=tag.U(at+12),a=at+tag.U(at+8);
            if(step<20||count>1024)return;
            for(int i=0;i<count;i++,a+=step){
                string key=strings.Str(tag.I(a+4));
                int type=tag.B(a+15),value=tag.I(a+16);
                string text=strings.Str(type==3?value:tag.I(a+8));
                if(element=="manifest"){
                    if(key=="package")package=text;
                    if(key=="versionName")Version=text;
                }else if(key=="label"){
                    if(type==1)labelId=value;
                    else label=text;
                }
            }
            if(element=="application")break;
        }
    }
    void Resources(Chunk table){
        if(table.Kind!=2)return;
        Chunk strings=null;
        foreach(var pack in table.Children()){
            if(pack.Kind==1)strings=pack;
            if(pack.Kind!=0x200||strings==null||pack.I(8)!=(int)((uint)labelId>>24))continue;
            int typeId=(labelId>>16)&255,entryId=labelId&65535;
            if(pack.Header>=288)typeId-=pack.I(284);
            foreach(var type in pack.Children()){
                if(type.Kind!=0x201||type.B(8)!=typeId)continue;
                int count=type.I(12),flags=type.B(9),off=-1;
                if(count<0||count>65536)continue;
                if((flags&1)!=0){
                    int lo=0,hi=count-1;
                    while(lo<=hi){
                        int mid=(lo+hi)/2,p=type.Header+mid*4,id=type.U(p);
                        if(id==entryId){off=type.U(p+2)*4;break;}
                        if(id<entryId)lo=mid+1;else hi=mid-1;
                    }
                }else if(entryId<count){
                    if((flags&2)==0)off=type.I(type.Header+entryId*4);
                    else{
                        int shortOff=type.U(type.Header+entryId*2);
                        if(shortOff!=65535)off=shortOff*4;
                    }
                }
                if(off<0)continue;
                int pos=checked(type.I(16)+off),ef=type.U(pos+2);
                if((ef&1)!=0)continue;
                bool compact=(ef&8)!=0;
                int v=compact?pos:checked(pos+type.U(pos));
                if((compact?ef>>8:type.B(v+3))!=3)continue;
                string text=strings.Str(type.I(v+4));
                if(text!=""){label=text;return;}
            }
        }
    }
}
}
