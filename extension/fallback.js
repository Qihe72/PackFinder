'use strict';
(async()=>{
 const key=location.hash.slice(1), row=(await chrome.storage.session.get(key))[key];
 await chrome.storage.session.remove(key);
 const tip=document.getElementById('tip');
 if(!row||Date.now()-row.time>120000){tip.textContent='已过期，请回到网页重新右键。';return;}
 if(!row.url){tip.textContent='这不是可传递的公网 HTTPS 文件链接。请在浏览器开始下载后，从扩展的「最近下载」选择，或下载完成后选回验真。';return;}
 document.getElementById('guide').hidden=false;
 tip.textContent='尚未连接寻包。目标域名 '+new URL(row.url).hostname+'，文件未经验证。';
 document.getElementById('retry').onclick=async()=>{
   try{if((await chrome.runtime.sendNativeMessage('com.qihe.packfinder',{url:row.url})).ok){tip.textContent='已发给寻包，请查看桌面窗口。';return;}}catch{}
   tip.textContent='连接失败，请确认已启用接入，或使用复制链接。';
 };
 document.getElementById('copy').onclick=async()=>{await navigator.clipboard.writeText(row.url+'#packfinder-send');tip.textContent='已复制，请回到寻包粘贴。';};
})();
