const assert=require('node:assert/strict'),vm=require('node:vm'),fs=require('node:fs');
const elements={};
function element(){return {children:[],classList:{toggle(){}},append(...kids){this.children.push(...kids)},replaceChildren(){this.children=[]}}}
const document={getElementById:id=>elements[id]??=element(),createElement:element};
let clip='',asked=0,removed=0,allow=false;
const chrome={
 tabs:{query:async()=>[{url:'https://www.netacad.com/cisco-packet-tracer',id:4}]},
 scripting:{executeScript:async()=>[{result:[['https://cdn.example.org/app.msi?key=temporary',false],['https://example.org/guide',false],['http://example.org/test.exe',true]]}]},
 permissions:{request:async()=>{asked++;return true},remove:async()=>{removed++}},
 downloads:{search:async()=>[{url:'https://example.org/get',filename:'app.exe',danger:'safe'},{url:'https://example.org/skip.exe',danger:'file'},{url:'https://example.org/private.exe',incognito:true}]}
};
const c=vm.createContext({URL,chrome,document,confirm:()=>allow,navigator:{clipboard:{writeText:async t=>clip=t}}});
for(const f of ['links.js','popup.js'])vm.runInContext(fs.readFileSync('extension/'+f,'utf8'),c);
setImmediate(async()=>{
 const rows=elements.list;
 assert.equal(rows.children.length,1);assert.equal(asked,0);
 const [,desc,btn]=rows.children[0].children;
 assert.match(desc.textContent,/跨域/);assert.ok(!desc.textContent.includes('temporary'));
 await btn.onclick();assert.equal(clip,'');allow=true;await btn.onclick();
 assert.equal(clip,'https://cdn.example.org/app.msi?key=temporary#packfinder-send');
 await elements.recent.onclick();assert.equal(asked,1);assert.equal(removed,1);
 assert.equal(rows.children.length,1);assert.equal(rows.children[0].children[0].textContent,'get');
 console.log('PASS popup mock: scan, consent, handoff, scoped history');
});
