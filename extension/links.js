'use strict';
function clean(raw,base){
  if(typeof raw!=='string'||!raw.trim()||raw.length>8192||/[\\\x00-\x1f\x7f]/.test(raw))return null;
  try{
    const u=new URL(raw,base);
    if(u.protocol!=='https:'||u.username||u.password||u.port||!u.hostname.includes('.')||
       /(?:\.$|\.local$|\.localhost$|^\d+\.\d+\.\d+\.\d+$|:)/i.test(u.hostname))return null;
    u.hash='';
    return u.href.length<=8192?u.href:null;
  }catch{return null;}
}
function installer(url){
  try{return /(?:\.(?:exe|msi|msix|msixbundle|appx|appxbundle|zip|7z|msu|apk|ipa)|\/download\/?)$/i.test(new URL(url).pathname);}
  catch{return false;}
}
if(typeof module!=='undefined')module.exports={clean,installer};
function candidate(item){
  return !!item&&item.state==='in_progress'&&!item.paused&&!item.incognito&&!item.byExtensionId&&
    item.danger==='safe'&&Number.isSafeInteger(item.id)&&!!clean(item.finalUrl||item.url)&&
    (/\.(exe|msi|msix|msixbundle|apk|ipa|appx|appxbundle|msu)$/i.test(new URL(item.finalUrl||item.url).pathname)||
    /\.(exe|msi|msix|msixbundle|apk|ipa|appx|appxbundle|msu)$/i.test(item.filename||''));
}
