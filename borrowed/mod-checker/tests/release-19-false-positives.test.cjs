const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

// Fixtures are strings and headers only; none of them contains runnable code.
function zip(items) {
  const locals = [], central = [];
  let offset = 0;
  for (const [filename, input] of items) {
    const data=Buffer.from(input);
    const name = Buffer.from(filename), l = Buffer.alloc(30), c = Buffer.alloc(46);
    l.writeUInt32LE(0x04034b50); c.writeUInt32LE(0x02014b50);
    for (const n of [18,22]) l.writeUInt32LE(data.length,n);
    for (const n of [20,24]) c.writeUInt32LE(data.length,n);
    l.writeUInt16LE(name.length,26); c.writeUInt16LE(name.length,28);
    c.writeUInt32LE(offset,42); offset += l.length+name.length+data.length;
    locals.push(l,name,data); central.push(c,name);
  }
  const end = Buffer.alloc(22); end.writeUInt32LE(0x06054b50);
  end.writeUInt16LE(items.length,8); end.writeUInt16LE(items.length,10);
  end.writeUInt32LE(central.reduce((s,b)=>s+b.length,0),12); end.writeUInt32LE(offset,16);
  return Buffer.concat([...locals,...central,end]);
}
const u2=x=>[x>>>8&255,x&255],u4=x=>[x>>>24,x>>>16&255,x>>>8&255,x&255];
const op=(n,i)=>[n,...u2(i)];
function cls(build){
 const cp=[null],add=e=>(cp.push(e),cp.length-1),utf=s=>add({t:1,s}),c=s=>add({t:7,i0:utf(s)}),l=s=>add({t:8,i0:utf(s)}),
  r=(o,m,d,t=10)=>add({t,i0:c(o),i1:add({t:12,i0:utf(m),i1:utf(d)})});
 const self='fixture/Test',ci=c(self),sp=c('java/lang/Object'),co=utf('Code');
 const methods=build({utf,c,l,r,self}).map(([access,n,d,body])=>{
  const code=[0,4,0,4,...u4(body.length),...body,0,0,0,0];
  return [...u2(access),...u2(utf(n)),...u2(utf(d)),0,1,...u2(co),...u4(code.length),...code];
 });
 const pool=cp.slice(1).flatMap(e=>e.t===1?[1,...u2(Buffer.byteLength(e.s)),...Buffer.from(e.s)]:[7,8].includes(e.t)?[e.t,...u2(e.i0)]:[e.t,...u2(e.i0),...u2(e.i1)]);
 const bytes=Buffer.from([0xca,0xfe,0xba,0xbe,0,0,0,52,...u2(cp.length),...pool,0,33,...u2(ci),...u2(sp),0,0,0,0,...u2(methods.length),...methods.flat(),0,0]);
 return bytes;
}
const {analyze}=require('./scanner-harness.cjs')();
const mod=['fabric.mod.json','{"schemaVersion":1,"id":"audit","version":"1"}'];
const scan=(...entries)=>analyze(new File([zip([mod,...entries])],'fixture.jar'),()=>{});
const hit=(r,id)=>r.findings.find(f=>f.rule.id===id);
test('ordinary Markdown cannot contribute behavioral or generic IOC findings',async()=>{
 const r=await scan(['docs/README.MD','Socket getInputStream ProcessBuilder\nPowerShell\nhttps://example.invalid/sample.jar']);
 assert.equal(r.verdict.level,'green');
 assert.ok(r.ctx.entries.some(e=>e.name==='docs/README.MD'));
});
test('a two-byte coincidence in plain text is not executable disguise',async()=>{
 const r=await scan(['assets/brands.txt','MZ Widgets: All rights reserved.']);
 assert.equal(r.verdict.level,'green');
 assert.ok(!hit(r,'h-ext-mismatch'));
});
test('a configured launcher does not implicate a file in another directory',async()=>{
 const cfg='[General]\nOverrideJavaLocation=true\nJavaPath=jre/bin/javaw.exe\n';
 const r=await analyze(new File([zip([['instance.cfg',cfg],['other/javaw.exe','non-program placeholder']])],'fixture.zip'),()=>{});
 assert.ok(!hit(r,'h-native-in-jar'));
 assert.equal(r.verdict.level,'amber');
});
test('a read and unrelated unused process builder in source do not establish remote execution',async()=>{
 const src='class C { String read(java.net.Socket s) throws Exception { return new java.io.DataInputStream(s.getInputStream()).readUTF(); } Object version() { return new ProcessBuilder("java", "-version"); } }';
 const r=await scan(['src/C.java',src]);
 assert.equal(r.rat?.rat,false);
});
test('discarded input and an unused JVM process builder do not establish remote execution',async()=>{
 const b=cls(({c,r,self})=>{
  const sock='java/net/Socket', input='java/io/InputStream', pb='java/lang/ProcessBuilder';
  const d='(Ljava/io/InputStream;)Ljava/util/List;';
  return [[8,'fixed',d,[...op(0xb8,r('java/util/Collections','emptyList','()Ljava/util/List;')),0xb0]],
   [8,'prepare','(Ljava/net/Socket;)V',[...op(0xbb,c(pb)),0x59,0x2a,...op(0xb6,r(sock,'getInputStream','()L'+input+';')),
    ...op(0xb8,r(self,'fixed',d)),...op(0xb7,r(pb,'<init>','(Ljava/util/List;)V')),0x57,0xb1]]];
 });
 const x=await scan(['fixture/Test.class',b]); assert.equal(x.rat?.rat,false);
});
test('a JVM local slot overwritten by an in-memory stream is no longer a network destination',async()=>{
 const b=cls(({c,r})=>{
  const sock='java/net/Socket', local='java/io/ByteArrayOutputStream';
  const owner='net/minecraft/client/session/Session';
  return [[8,'localCheck','(Ljava/net/Socket;L'+owner+';)V',[
   0x2a,...op(0xb6,r(sock,'getOutputStream','()Ljava/io/OutputStream;')),0x4d,
   ...op(0xbb,c(local)),0x59,...op(0xb7,r(local,'<init>','()V')),0x4d,
   0x2c,0x2b,...op(0xb6,r(owner,'getAccessToken','()Ljava/lang/String;')),
   ...op(0xb6,r('java/lang/String','length','()I')),...op(0xb6,r('java/io/OutputStream','write','(I)V')),0xb1]]];
 });
 const x=await scan(['fixture/Test.class',b]); assert.notEqual(x.verdict.level,'red');
});
test('a structurally verified Windows binary still counts when named Markdown',async()=>{
 const data=Buffer.alloc(512);
 data.write('MZ'); data.writeUInt32LE(64,60); data.write('PE\0\0',64);
 data.writeUInt16LE(0x8664,68); data.writeUInt16LE(1,70); data.writeUInt16LE(0xf0,84);
 data.writeUInt16LE(0x22,86); data.writeUInt16LE(0x20b,88);
 const r=await scan(['docs/README.md',data]);
 assert.equal(hit(r,'h-ext-mismatch')?.rule.tier,'red');
});
test('an exact known-family Markdown hash reports the family; similar content does not',async()=>{
 const os=require('node:os'), crypto=require('node:crypto');
 const dir=fs.mkdtempSync(path.join(os.tmpdir(),'scanner-md-test-'));
 try{
  const content='A harmless fixture representing an exact known-document fingerprint.';
  const sha=crypto.createHash('sha256').update(content).digest('hex');
  const source=fs.readFileSync(path.join(__dirname,'../minecraft-mod-malware-checker.html'),'utf8');
  const html=path.join(dir,'candidate.html');
  // Configure a throwaway scanner instance. No mock matching logic or production blacklist entries.
  fs.writeFileSync(html,source.replace('const MALWARE_MARKDOWN_SHA256=Object.freeze({});',
    'const MALWARE_MARKDOWN_SHA256=Object.freeze('+JSON.stringify({[sha]:'fractureiser'})+');'));
  const exact=require('./scanner-harness.cjs')(html).analyze;
  for(const suffix of ['', ' (different file)']){
   const r=await exact(new File([zip([mod,['DOC.md',content+suffix]])],'fixture.jar'),()=>{});
   assert.equal(hit(r,'fam-markdown-sha256')?.rule.family,suffix?undefined:'fractureiser');
  }
 }finally{fs.rmSync(dir,{recursive:true,force:true});}
});
