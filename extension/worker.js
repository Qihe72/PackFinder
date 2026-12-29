'use strict';
importScripts('links.js');
const host='com.qihe.packfinder';
chrome.runtime.onInstalled.addListener(()=>{
  chrome.contextMenus.removeAll(()=>{
    chrome.contextMenus.create({id:'send',title:'使用寻包下载此链接',contexts:['link']});
    chrome.contextMenus.create({id:'page',title:'使用寻包解析本页',contexts:['page'],documentUrlPatterns:['https://*/*']});
  });
});
chrome.contextMenus.onClicked.addListener(async info=>{
  const raw=info.menuItemId==='send'?info.linkUrl:info.pageUrl;
  const url=clean(raw);
  if(url){
    try{
      const r=await chrome.runtime.sendNativeMessage(host,{url});
      if(r&&r.ok)return;
    }catch{}
  }
  // Keep private parameters in session memory only, never in the tab URL.
  const id=crypto.randomUUID();
  await chrome.storage.session.set({[id]:{url,time:Date.now()}});
  await chrome.tabs.create({url:chrome.runtime.getURL('fallback.html#'+id)});
});

// Opt-in only. The tab receives a numeric download ID, never the URL.
const pendingOffers=new Set();
async function offerDownload(item){
  if(!candidate(item)||pendingOffers.has(item.id))return;
  pendingOffers.add(item.id);
  try{
    if(!(await chrome.storage.local.get('offer')).offer)return;
    const key='offered_'+item.id;
    if((await chrome.storage.session.get(key))[key])return;
    await chrome.storage.session.set({[key]:true});
    try{await chrome.tabs.create({url:chrome.runtime.getURL('handoff.html#'+item.id)})}
    catch{await chrome.storage.session.remove(key)}
  }finally{pendingOffers.delete(item.id)}
}
async function updateDownload(delta){
  const key='offered_'+delta.id;
  if(delta.state&&delta.state.current!=='in_progress'){
    await chrome.storage.session.remove(key);return;
  }
  if(!delta.filename&&!delta.danger&&!delta.finalUrl)return;
  try{
    if(!(await chrome.storage.local.get('offer')).offer)return;
    const [item]=await chrome.downloads.search({id:delta.id});
    await offerDownload(item);
  }catch{}
}
function listen(){
  if(!chrome.downloads)return;
  if(!chrome.downloads.onCreated.hasListener(offerDownload))chrome.downloads.onCreated.addListener(offerDownload);
  if(!chrome.downloads.onChanged.hasListener(updateDownload))chrome.downloads.onChanged.addListener(updateDownload);
}
listen();
if(chrome.permissions)chrome.permissions.onAdded.addListener(listen);

// Keep recovery alive if the user closes the prompt while the bridge responds.
if(chrome.runtime.onMessage)chrome.runtime.onMessage.addListener((msg,sender,reply)=>{
  if(!msg||(sender.url||'').split('#')[0]!==chrome.runtime.getURL('handoff.html')||!Number.isSafeInteger(msg.id))return;
  takeover(msg).then(reply);return true;
});
async function takeover({id,url}){
  let paused=false;
  try{
    const [item]=await chrome.downloads.search({id});
    if(!candidate(item)||clean(item.finalUrl||item.url)!==url||!(await chrome.storage.local.get('offer')).offer)throw Error();
    await chrome.downloads.pause(id);paused=true;
    const r=await chrome.runtime.sendNativeMessage(host,{url});
    if(!r||!r.ok)throw Error();
    return '已发送，浏览器已暂停。请查看寻包进度。若无法下载，请在浏览器下载记录中恢复。';
  }catch{
    if(paused)try{await chrome.downloads.resume(id)}catch{return '未接力，请在浏览器下载记录中手动恢复。'}
    return '未接力，请查看浏览器下载记录。';
  }
}
