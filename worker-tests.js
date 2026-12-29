const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict'),crypto=require('node:crypto');
const manifest=require('./extension/manifest.json');
const id=crypto.createHash('sha256').update(Buffer.from(manifest.key,'base64')).digest('hex').slice(0,32).replace(/./g,c=>String.fromCharCode(97+parseInt(c,16)));
assert(fs.readFileSync('Bridge.cs','utf8').includes('chrome-extension://'+id+'/'));
let changed,session={},onDownload,enabled=false,paused=0,resumed=0,init,click,menus=[],messages=[],tabs=[],ok=true;
const chrome={
 runtime:{onInstalled:{addListener:f=>init=f},getURL:x=>x,sendNativeMessage:async(h,msg)=>{assert.equal(h,'com.qihe.packfinder');messages.push(msg.url);return {ok}}},
 contextMenus:{onClicked:{addListener:f=>click=f},removeAll:f=>{menus=[];f()},create:m=>menus.push(m)},
 downloads:{onChanged:{hasListener:()=>false,addListener:f=>changed=f},onCreated:{hasListener:()=>false,addListener:f=>onDownload=f},pause:async()=>paused++,resume:async()=>resumed++},
 tabs:{create:async x=>tabs.push(x.url)},storage:{local:{get:async()=>({offer:enabled})},session:{get:async()=>session,set:async o=>Object.assign(session,o),remove:async k=>delete session[k]}}
};
const ctx=vm.createContext({chrome,URL,crypto,importScripts:f=>vm.runInContext(fs.readFileSync('extension/'+f,'utf8'),ctx)});
vm.runInContext(fs.readFileSync('extension/'+manifest.background.service_worker,'utf8'),ctx);
(async()=>{
init();init();
assert.equal(menus.length,2);assert(menus[0].contexts.includes('link'));
await click({menuItemId:'send',linkUrl:'https://cdn.example.org/setup.exe?key=secret',pageUrl:'https://example.org'});
assert.equal(messages[0],'https://cdn.example.org/setup.exe?key=secret');assert.equal(tabs.length,0);
ok=false;
await click({menuItemId:'send',linkUrl:'https://example.org/a.msi?key=secret'});
assert(tabs[0].startsWith('fallback.html#')&&!tabs[0].includes('secret'));
await click({menuItemId:'send',linkUrl:'javascript:void(0)'});
assert.equal(messages.length,2);
const item={id:5,url:'https://example.org/setup.exe?key=sensitive',danger:'safe',state:'in_progress'};
chrome.downloads.search=async()=>[item];
tabs=[];await onDownload(item);assert.equal(tabs.length,0);enabled=true;
for(const bad of [{incognito:true},{danger:'file'},{state:'complete'},{paused:true}])await onDownload({...item,...bad});
await onDownload(item);assert.deepEqual(tabs,['handoff.html#5']);
await changed({id:5,filename:{current:'setup.exe'}});assert.equal(tabs.length,1);
chrome.downloads.search=async()=>[{...item,id:6,url:'https://example.org/get',filename:'setup.exe'}];
await changed({id:6,filename:{current:'setup.exe'}});assert.equal(tabs[1],'handoff.html#6');
chrome.downloads.search=async()=>[item];
await ctx.takeover({...item,url:item.url+'changed'});assert.equal(paused,0);
await ctx.takeover(item);assert.equal(paused,1);assert.equal(resumed,1);
ok=true;await ctx.takeover(item);assert.equal(paused,2);assert.equal(resumed,1);
console.log('PASS opt-in progress tab, private/danger exclusion, pause and failure recovery');
console.log('PASS right click registration, ID, routing and fallback');
})();
