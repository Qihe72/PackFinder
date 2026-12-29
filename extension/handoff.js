'use strict';
const el=id=>document.getElementById(id),id=Number(location.hash.slice(1));
let url='',busy=false,timer;
const size=n=>(n/1048576).toFixed(2)+' MB';
const read=async()=> (await chrome.downloads.search({id}))[0];
function stop(text){
  busy=true;clearInterval(timer);el("state").textContent="寻包　/　接力状态";el('take').disabled=true;el('hint').textContent=text;
  el('stay').textContent='关闭此页';
}
async function refresh(){
  try{
    const item=await read();
    if(busy)return;
    if(!candidate(item))return stop('浏览器任务已结束、暂停或不适合接力，请查看浏览器下载记录。');
    url=clean(item.finalUrl||item.url);
    const u=new URL(url),n=item.bytesReceived,total=item.totalBytes;
    el('file').textContent=(item.filename||u.pathname).split(/[\\/]/).pop();
    el('host').textContent='实际来源　'+u.hostname+(u.search?' · 含参数，可能是临时凭据，请勿分享':'');
    el('amount').textContent='浏览器　'+size(n)+(total>0?' / '+size(total)+'　'+Math.floor(100*n/total)+'%':'');
    if(total>0)el('bar').value=n/total;
    el('take').disabled=false;
  }catch{stop('无法读取任务，请在浏览器继续下载。')}
}
el('stay').onclick=()=>window.close();
el('take').onclick=async()=>{
  if(busy||!url)return;
  busy=true;el('take').disabled=true;
  try{stop(await chrome.runtime.sendMessage({id,url})||'请在浏览器下载记录中查看任务。')}
  catch{stop('连接中断，请在浏览器下载记录中查看任务。')}
};
timer=setInterval(refresh,600);refresh();
