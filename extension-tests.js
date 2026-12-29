const {clean,installer}=require('./extension/links.js');
const assert=require('assert'), B='https://example.com';
assert.strictEqual(clean('/a/b?x=1#frag',B),B+'/a/b?x=1');
assert.ok(clean('HTTPS://ExAmPlE.CoM/Path',B));
for(const s of ['https://u:p@example.com/a','https://example.com:8443/a','https://192.168.1.1/a','https://box.local/a','https://intranet/a','http://example.com/a','javascript:alert(1)','https://[::1]/a','https://a.example.org\\file.exe'])
  assert.strictEqual(clean(s,B),null);
for(const s of ['/get?file=a.exe','/file?name=a.exe#x','/downloader'])assert.strictEqual(installer(B+s),false);
for(const s of ['/setup.exe','/a/b.MSI','/x/Y.Msix','/pkg.zip','/Download.EXE','/download','/a.exe.zip','/a.zip?x=.exe'])assert.strictEqual(installer(B+s),true);
console.log('PASS 22 extension checks');
