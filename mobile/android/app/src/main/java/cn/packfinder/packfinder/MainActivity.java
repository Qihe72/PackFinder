package cn.packfinder.packfinder;

import android.content.*;
import android.content.pm.*;
import android.database.Cursor;
import android.net.Uri;
import android.provider.DocumentsContract;
import android.provider.DocumentsContract.Document;
import androidx.core.content.FileProvider;
import io.flutter.embedding.android.FlutterActivity;
import io.flutter.embedding.engine.FlutterEngine;
import io.flutter.plugin.common.MethodChannel;
import java.io.*;
import java.util.*;
import java.util.zip.*;

public class MainActivity extends FlutterActivity {
  private MethodChannel.Result waiting;
  private File root;
  private File pendingSave;
  private final Set<String> accessible = Collections.synchronizedSet(new HashSet<>());
  private final Set<String> visible = Collections.synchronizedSet(new HashSet<>());
  private interface Job {Object run() throws Exception;}
  private void background(MethodChannel.Result res,Job job){
    new Thread(()->{try{Object data=job.run();runOnUiThread(()->res.success(data));}
      catch(Exception e){runOnUiThread(()->res.error("file","无法读取或写入，请检查授权和可用空间。",null));}}).start();
  }
  private Map<String,String> row(String name,String id,String version){
    Map<String,String> m=new HashMap<>();m.put("name",name);m.put("id",id);m.put("version",version);return m;
  }
  private List<Map<String,String>> apps(){
    List<Map<String,String>> rows=new ArrayList<>();
    PackageManager pm=getPackageManager();
    for(ResolveInfo r:pm.queryIntentActivities(new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER),0)){
      String id=r.activityInfo.packageName;
      if(!visible.add(id)&&rows.stream().anyMatch(x->id.equals(x.get("id"))))continue;
      try{rows.add(row(r.loadLabel(pm).toString(),id,pm.getPackageInfo(id,0).versionName));}catch(Exception ignored){}
    }
    return rows;
  }
  private String export(String id)throws Exception{
    if(!visible.contains(id))throw new IOException();
    ApplicationInfo app=getPackageManager().getApplicationInfo(id,0);
    boolean split=app.splitSourceDirs!=null&&app.splitSourceDirs.length>0;
    File out=new File(root,id+"-"+System.currentTimeMillis()+(split?".zip":".apk"));
    File tmp=File.createTempFile("backup",".part",getCacheDir());
    try{
      try(OutputStream stream=new BufferedOutputStream(new FileOutputStream(tmp))){
        if(split){
          try(ZipOutputStream z=new ZipOutputStream(stream)){
            List<String> paths=new ArrayList<>();paths.add(app.sourceDir);Collections.addAll(paths,app.splitSourceDirs);
            for(String p:paths){z.putNextEntry(new ZipEntry(new File(p).getName()));copy(p,z);z.closeEntry();}
          }
        }else copy(app.sourceDir,stream);
      }
      if(!tmp.renameTo(out))throw new IOException();
      return out.getAbsolutePath();
    }finally{if(tmp.exists())tmp.delete();}
  }
  private void copy(String path,OutputStream out)throws Exception{
    try(InputStream in=new FileInputStream(path)){byte[] b=new byte[65536];int n;while((n=in.read(b))!=-1)out.write(b,0,n);}
  }
  private List<Map<String,String>> scan(Uri tree){
    List<Map<String,String>> rows=new ArrayList<>();
    ArrayDeque<String> dirs=new ArrayDeque<>();dirs.add(DocumentsContract.getTreeDocumentId(tree));
    Set<String> visited=new HashSet<>();
    while(!dirs.isEmpty()&&rows.size()<500&&visited.size()<1500){
      String id=dirs.remove();if(!visited.add(id))continue;
      Uri children=DocumentsContract.buildChildDocumentsUriUsingTree(tree,id);
      try(Cursor c=getContentResolver().query(children,new String[]{Document.COLUMN_DOCUMENT_ID,Document.COLUMN_DISPLAY_NAME,Document.COLUMN_MIME_TYPE},null,null,null)){
        if(c==null)continue;
        while(c.moveToNext()&&rows.size()<500){
          String key=c.getString(0),name=c.getString(1);
          if(Document.MIME_TYPE_DIR.equals(c.getString(2)))dirs.add(key);
          else if(name!=null&&name.matches("(?i).+\\.(apk|apks|xapk|ipa|zip|msi|msix|msixbundle|exe)$")){
            String path=DocumentsContract.buildDocumentUriUsingTree(tree,key).toString();
            accessible.add(path);rows.add(row(name,path,""));
          }
        }
      }catch(Exception denied){if(visited.size()==1)throw new IllegalStateException(denied);}
    }
    return rows;
  }
  @Override protected void onActivityResult(int code,int result,Intent data){
    super.onActivityResult(code,result,data);
    if((code!=419&&code!=420)||waiting==null)return;
    MethodChannel.Result res=waiting;waiting=null;
    File toSave=pendingSave;pendingSave=null;
    if(result!=RESULT_OK||data==null||data.getData()==null){res.success(null);return;}
    if(code==420){
      background(res,()->{
        try(OutputStream out=getContentResolver().openOutputStream(data.getData(),"wt")){
          if(out==null||toSave==null)throw new IOException();
          copy(toSave.getAbsolutePath(),out);
        }
        return true;
      });
      return;
    }
    Uri tree=data.getData();background(res,()->scan(tree));
  }
  @Override public void configureFlutterEngine(FlutterEngine engine){
    super.configureFlutterEngine(engine);root=new File(getFilesDir(),"packages");root.mkdirs();
    new MethodChannel(engine.getDartExecutor().getBinaryMessenger(),"packfinder/device").setMethodCallHandler((call,res)->{
      try{
        String arg=call.arguments instanceof String?(String)call.arguments:"";
        switch(call.method){
          case "root":res.success(root.getAbsolutePath());break;
          case "apps":background(res,this::apps);break;
          case "export":background(res,()->export(arg));break;
          case "save":
            if(waiting!=null){res.error("busy","文件选择器已打开",null);break;}
            File original=new File(arg).getCanonicalFile();
            if(!original.isFile()||!root.getCanonicalFile().equals(original.getParentFile()))throw new IOException();
            Intent create=new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
              .setType("application/octet-stream").putExtra(Intent.EXTRA_TITLE,original.getName().replaceFirst("^[a-f0-9]{8}-",""));
            startActivityForResult(create,420);pendingSave=original;waiting=res;break;
          case "pick":
            if(waiting!=null){res.error("busy","文件选择器已打开",null);break;}
            startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE),419);waiting=res;break;
          case "web":
            if(!arg.startsWith("https://"))throw new IOException();
            startActivity(new Intent(Intent.ACTION_VIEW,Uri.parse(arg)).addCategory(Intent.CATEGORY_BROWSABLE));res.success(null);break;
          case "share":
            Uri uri;
            if(accessible.contains(arg))uri=Uri.parse(arg);
            else{
              File file=new File(arg).getCanonicalFile();
              if(!file.isFile()||!root.getCanonicalFile().equals(file.getParentFile()))throw new IOException();
              uri=FileProvider.getUriForFile(this,getPackageName()+".files",file);
            }
            Intent share=new Intent(Intent.ACTION_SEND).setType("application/octet-stream").putExtra(Intent.EXTRA_STREAM,uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            share.setClipData(ClipData.newRawUri("package",uri));
            startActivity(Intent.createChooser(share,"保存或分享安装包"));res.success(null);break;
          default:res.notImplemented();
        }
      }catch(Exception e){res.error("action","系统无法处理该操作，请检查文件或浏览器。",null);}
    });
  }
}
