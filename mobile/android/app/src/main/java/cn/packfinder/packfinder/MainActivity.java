package cn.packfinder.packfinder;

import android.content.*;
import android.content.pm.*;
import android.database.Cursor;
import android.net.Uri;
import android.provider.DocumentsContract;
import android.provider.DocumentsContract.Document;
import android.os.ParcelFileDescriptor;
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
  private volatile String picked;
  private boolean authorized(String id){return id.equals(picked)||accessible.contains(id);}
  private Map<String,String> single(Uri uri)throws IOException{
    if(!"content".equals(uri.getScheme()))throw new IOException();
    String id=uri.toString();
    Map<String,String> m=row("未知文件",id,"");
    try(Cursor cursor=getContentResolver().query(uri,new String[]{android.provider.OpenableColumns.DISPLAY_NAME,android.provider.OpenableColumns.SIZE},null,null,null)){
      if(cursor!=null&&cursor.moveToFirst()){
        if(!cursor.isNull(0))m.put("name",cursor.getString(0));
        if(!cursor.isNull(1))m.put("size",cursor.getString(1));
      }
    }
    picked=id;return m;
  }
  private String digest(String id)throws Exception{
    if(!authorized(id))throw new IOException();
    java.security.MessageDigest sha=java.security.MessageDigest.getInstance("SHA-256");
    try(InputStream stream=getContentResolver().openInputStream(Uri.parse(id))){
      if(stream==null)throw new IOException();
      byte[] data=new byte[131072];int n;
      while((n=stream.read(data))!=-1)sha.update(data,0,n);
    }
    StringBuilder result=new StringBuilder();
    for(byte b:sha.digest())result.append(String.format(Locale.ROOT,"%02x",b&255));
    return result.toString();
  }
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
    String rootId=DocumentsContract.getTreeDocumentId(tree),title="";
    try(Cursor top=getContentResolver().query(DocumentsContract.buildDocumentUriUsingTree(tree,rootId),
        new String[]{Document.COLUMN_DISPLAY_NAME},null,null,null)){
      if(top!=null&&top.moveToFirst()&&!top.isNull(0))title=top.getString(0);
    }catch(Exception ignored){}
    Map<String,String> folders=new HashMap<>();folders.put(rootId,title);
    ArrayDeque<String> dirs=new ArrayDeque<>();dirs.add(rootId);
    Set<String> visited=new HashSet<>();
    Set<String> selected=new HashSet<>();
    while(!dirs.isEmpty()&&rows.size()<500&&visited.size()<1500){
      String id=dirs.remove();if(!visited.add(id))continue;
      Uri children=DocumentsContract.buildChildDocumentsUriUsingTree(tree,id);
      try(Cursor c=getContentResolver().query(children,new String[]{Document.COLUMN_DOCUMENT_ID,Document.COLUMN_DISPLAY_NAME,Document.COLUMN_MIME_TYPE,Document.COLUMN_SIZE},null,null,null)){
        if(c==null)continue;
        while(c.moveToNext()&&rows.size()<500){
          String key=c.getString(0),name=c.getString(1);
          if(key==null||name==null)continue;
          if(Document.MIME_TYPE_DIR.equals(c.getString(2))){
            if(!folders.containsKey(key)&&folders.size()<1500){
              folders.put(key,folders.get(id)+"/"+name);dirs.add(key);
            }
          }else if(name.matches("(?i).+\\.(apk|apks|apkm|xapk|ipa|zip|msi|msix|msixbundle|exe)$")){
            String path=DocumentsContract.buildDocumentUriUsingTree(tree,key).toString();
            if(!selected.add(path))continue;
            Map<String,String> item=row(name,path,"");
            item.put("folder",folders.get(id));
            if(c.getColumnCount()>3&&!c.isNull(3))item.put("size",c.getString(3));
            rows.add(item);
          }
        }
      }catch(Exception denied){if(visited.size()==1)throw new IllegalStateException(denied);}
    }
    synchronized(accessible){accessible.clear();accessible.addAll(selected);}
    return rows;
  }
  // SAF providers can expose a non-seekable stream. Keep name/folder results in that case.
  private byte[] slice(String id,long offset,int length)throws IOException{
    if(!authorized(id)||offset<0||length<0||length>8388608)throw new IOException();
    ParcelFileDescriptor fd=getContentResolver().openFileDescriptor(Uri.parse(id),"r");
    if(fd==null)throw new IOException();
    try(FileInputStream input=new ParcelFileDescriptor.AutoCloseInputStream(fd)){
      if(length==0){
        long size=input.getChannel().size();
        return java.nio.ByteBuffer.allocate(8).putLong(size).array();
      }
      input.getChannel().position(offset);
      byte[] data=new byte[length];new DataInputStream(input).readFully(data);return data;
    }
  }
  @Override protected void onActivityResult(int code,int result,Intent data){
    super.onActivityResult(code,result,data);
    if((code!=419&&code!=420&&code!=421)||waiting==null)return;
    MethodChannel.Result res=waiting;waiting=null;
    File toSave=pendingSave;pendingSave=null;
    if(result!=RESULT_OK||data==null||data.getData()==null){res.success(null);return;}
    if(code==421){background(res,()->single(data.getData()));return;}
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
          case "digest":background(res,()->digest(arg));break;
          case "pickFile":
            if(waiting!=null){res.error("busy","文件选择器已打开",null);break;}
            startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
              .setType("*/*").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION),421);waiting=res;break;
          case "pick":
            if(waiting!=null){res.error("busy","文件选择器已打开",null);break;}
            startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE),419);waiting=res;break;
          case "slice":
            String id=call.argument("id");
            Number offset=call.argument("offset"),length=call.argument("length");
            background(res,()->slice(id,offset.longValue(),length.intValue()));break;
          case "web":
            if(!arg.startsWith("https://"))throw new IOException();
            startActivity(new Intent(Intent.ACTION_VIEW,Uri.parse(arg)).addCategory(Intent.CATEGORY_BROWSABLE));res.success(null);break;
          case "share":
            Uri uri;
            if(authorized(arg))uri=Uri.parse(arg);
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
