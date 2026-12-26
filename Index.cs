using System;
using System.Text;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Linq;
using System.Text.RegularExpressions;
namespace PackFinder {
// Everything WM_COPYDATA v1. The IPC payload uses 32-bit integers even on x64.
class Index:NativeWindow {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string name,string title);
    [StructLayout(LayoutKind.Sequential)]struct Copy {public IntPtr Id;public int Size;public IntPtr Buffer;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessageTimeout(IntPtr hwnd,int msg,IntPtr wp,ref Copy lp,uint flags,uint timeout,out IntPtr result);
    List<string> paths;
    const int Reply=0x47A1;
    static string Read(byte[] b,int offset){
        if(offset<28 || offset>=b.Length-1 || (offset&1)!=0)throw new FormatException();
        int to=offset;while(to+1<b.Length && (b[to]!=0||b[to+1]!=0))to+=2;
        return Encoding.Unicode.GetString(b,offset,to-offset);
    }
    internal static List<string> Parse(byte[] b){
        int count=BitConverter.ToInt32(b,20);
        if(count<0||count>1500||28+12*count>b.Length)throw new FormatException();
        var result=new List<string>();
        for(int i=0;i<count;i++){
            int start=28+i*12;
            if((BitConverter.ToInt32(b,start)&1)!=0)continue;
            string file=Read(b,BitConverter.ToInt32(b,start+4)),dir=Read(b,BitConverter.ToInt32(b,start+8));
            if(Regex.IsMatch(dir,@"^[a-zA-Z]:\\") && Path.GetFileName(file)==file && !file.Contains(":"))result.Add(Path.Combine(dir,file));
        }
        return result;
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==74 && m.LParam!=IntPtr.Zero){
            var cp=(Copy)Marshal.PtrToStructure(m.LParam,typeof(Copy));
            if(cp.Id.ToInt64()==Reply && cp.Size>=28&&cp.Size<16777216 && cp.Buffer!=IntPtr.Zero){
                try{var b=new byte[cp.Size];Marshal.Copy(cp.Buffer,b,0,b.Length);paths=Parse(b);m.Result=(IntPtr)1;return;}catch{}
            }
        }
        base.WndProc(ref m);
    }
    public static List<string> Find(Query q,CancellationToken ct){
        var hwnd=FindWindow("EVERYTHING_TASKBAR_NOTIFICATION",null);
        if(hwnd==IntPtr.Zero)hwnd=FindWindow("EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)",null);
        if(hwnd==IntPtr.Zero)return null;
        var client=new Index();
        try{
            client.CreateHandle(new CreateParams{Parent=new IntPtr(-3)});
            string query="file: ext:"+Engine.SearchExtensions+" <"+
                String.Join("|",q.Terms.Concat(new[]{q.Raw}).Select(t=>"\""+t+"\""))+">";
            byte[] words=Encoding.Unicode.GetBytes(query+"\0");
            var cp=new Copy{Id=(IntPtr)2,Size=words.Length+20,Buffer=Marshal.AllocHGlobal(words.Length+20)};
            try{
                // EVERYTHING_IPC_MATCHPATH includes application folders above setup.exe.
                Marshal.Copy(new int[]{(int)client.Handle.ToInt64(),Reply,4,0,1500},0,cp.Buffer,5);
                Marshal.Copy(words,0,IntPtr.Add(cp.Buffer,20),words.Length);
                IntPtr ok;
                if(SendMessageTimeout(hwnd,74,client.Handle,ref cp,2,800,out ok)==IntPtr.Zero)return null;
                for(int n=0;n<130 && client.paths==null && !ct.IsCancellationRequested;n++){Application.DoEvents();Thread.Sleep(12);}
                return client.paths;
            }finally{Marshal.FreeHGlobal(cp.Buffer);}
        }catch{return null;}finally{if(client.Handle!=IntPtr.Zero)client.DestroyHandle();}
    }
}
}
