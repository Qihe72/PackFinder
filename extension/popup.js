'use strict';
const el=id=>document.getElementById(id);
const say=text=>el('msg').textContent=text;
let origin='',tab,mode=0;
async function send(raw){
  const url=clean(raw);
  if(!url)return say('仅接受标准 HTTPS 公网域名。');
  const u=new URL(url);
  if((u.hostname!==origin||u.search)&&!confirm('目标域名  '+u.hostname+'\n'+(u.hostname!==origin?'与网页域名不同，请核对来源。\n':'')+(u.search?'含查询参数，可能有临时凭据。请勿分享。\n':'')+'确认发送给寻包？'))return;
  try{
    if(chrome.runtime){
      try{if((await chrome.runtime.sendNativeMessage('com.qihe.packfinder',{url})).ok)return say('已发送，请查看寻包窗口。');}catch{}
      if(u.search&&!confirm('寻包未连接。链接含参数，改为复制到系统剪贴板？'))return;
    }
    await navigator.clipboard.writeText(url+'#packfinder-send');
    say('链接已复制。返回寻包，点「从剪贴板接收」或首页「粘贴链接」。');
  }catch{say('剪贴板不可用，请在浏览器手动复制下载链接。');}
}
function show(urls,history){
  const list=el('list'); list.replaceChildren();
  const unique=[...new Set(urls.filter(Boolean))].slice(0,35);
  say(unique.length?(history?'请选择本人刚下载的安装包。':'请选择安装包，核对域名和系统版本。'):
    (history?'未找到近期安装包。可在浏览器下载完成后，用寻包识别文件。':'开启下方「自动识别安装包」，再到官网点下载即可。需要登录时请先登录。'));
  for(const url of unique){
    const u=new URL(url),item=document.createElement('article'),title=document.createElement('strong'),info=document.createElement('span'),button=document.createElement('button');
    title.textContent=(u.pathname.split('/').filter(Boolean).pop()||'下载地址').slice(0,115);
    const other=u.hostname!==origin;
    info.textContent=(other?'跨域 · 待核实':'同域 · 待验真')+'  '+u.hostname+(u.search?'  ·  含参数':'');
    if(other||u.search)info.className='risk';
    button.textContent='用寻包下载';button.onclick=()=>send(url);item.append(title,info,button);list.append(item);
  }
}
function select(history){
  el('scan').classList.toggle('active',!history);el('recent').classList.toggle('active',history);
  el('list').replaceChildren();say('正在查找…');return ++mode;
}
async function scan(){
  const id=select(false);
  try{
    [tab]=await chrome.tabs.query({active:true,currentWindow:true});
    const url=clean(tab.url); if(!url)throw Error();
    origin=new URL(url).hostname;el('host').textContent='网页来源  '+origin;
    el('page').hidden=false;el('page').onclick=()=>send(url);
    const [data]=await chrome.scripting.executeScript({target:{tabId:tab.id},func:()=>{
      const out=[];
      for(const a of document.querySelectorAll('a[href],[data-download-url]')){
        const raw=a.getAttribute('data-download-url')||a.getAttribute('href');
        if(!raw||raw.startsWith('#'))continue;
        try{const u=new URL(raw,document.baseURI);if(u.protocol==='https:')out.push([u.href,a.hasAttribute('download')||a.hasAttribute('data-download-url')]);}catch{}
        if(out.length===2000)break;
      }
      return out;
    }});
    if(id===mode)show(data.result.filter(([u,marked])=>marked||installer(u)).map(([u])=>clean(u)),false);
  }catch{if(id===mode)say('请在 HTTPS 软件官网打开扩展，或使用「最近下载」。');}
}
async function recent(){
  const id=select(true);
  try{
    const granted=await chrome.permissions.request({permissions:['downloads']});
    if(!granted)return say('没有下载记录权限。可在当前页面查找，或手动复制链接。');
    const items=await chrome.downloads.search({limit:30,orderBy:['-startTime'],startedAfter:new Date(Date.now()-3600000).toISOString()});
    if(id===mode)show(items.filter(x=>!x.incognito&&['safe',undefined].includes(x.danger)&&
      (installer(x.url)||installer(x.finalUrl)||/\.(exe|msi|msix|zip|7z|apk|ipa|msixbundle|appx|appxbundle|msu)$/i.test(x.filename||'')))
      .map(x=>clean(x.finalUrl||x.url)),true);
  }catch{say('无法读取最近下载。请使用浏览器下载记录手动复制链接。');}
  finally{try{if(!chrome.storage||!(await chrome.storage.local.get("offer")).offer)await chrome.permissions.remove({permissions:['downloads']});}catch{}}
}
el('scan').onclick=scan;el('recent').onclick=recent;scan();
const offer=el('offer');
if(chrome.storage){
  offer.disabled=true;
  Promise.all([chrome.storage.local.get('offer'),chrome.permissions.contains({permissions:['downloads']})])
    .then(([prefs,allowed])=>{offer.checked=!!prefs.offer&&allowed;offer.disabled=false});
  offer.onchange=async()=>{
    offer.disabled=true;
    try{
      if(offer.checked&&!await chrome.permissions.request({permissions:['downloads']}))offer.checked=false;
      await chrome.storage.local.set({offer:offer.checked});
      if(!offer.checked)await chrome.permissions.remove({permissions:['downloads']});
      else say('已启用。遇到可接力的安装包时会提示。');
    }finally{offer.disabled=false}
  };
}
