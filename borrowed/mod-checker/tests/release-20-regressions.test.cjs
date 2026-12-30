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

const engine=require('./scanner-harness.cjs')();
const mod=['fabric.mod.json','{"schemaVersion":1,"id":"fixture","version":"1"}'];
const scan=(...rows)=>engine.analyze(new File([zip([mod,...rows])],'fixture.jar'),()=>{});
const hit=(r,id)=>r.findings.find(f=>f.rule.id===id);
const fake=['Q'.repeat(24),'R'.repeat(6),'S'.repeat(27)].join('.');
test('an explicitly bound native export is Review; a comment remains clear',async()=>{
 const ref='using System.Runtime.InteropServices; class Example { [DllImport("ntdll.dll", EntryPoint = "LdrLoadDll")] static extern int Binding(); }';
 assert.equal(hit(await scan(['src/Binding.cs',ref]),'dll-reflective')?.rule.tier,'amber');
 assert.equal(hit(await scan(['src/Binding.cs','// '+ref]),'dll-reflective'),undefined);
});
test('nested coherent mining settings are surfaced without joining unrelated settings',async()=>{
 const pool={host:'pool.fixture.invalid',port:19001};
 const a=await scan(['config/settings.json',JSON.stringify({settings:{algorithm:'rx/0',pool}})]);
 const b=await scan(['config/settings.json',JSON.stringify({display:{algorithm:'rx/0'},api:{pool}})]);
 assert.equal(hit(a,'miner-wallet-cfg')?.rule.tier,'orange');
 assert.equal(hit(b,'miner-wallet-cfg'),undefined);
});
test('property list credential field gets Review without leaking its contents',async()=>{
 const data='<?xml version="1.0"?><plist version="1.0"><dict><key>Discord</key><dict><key>account</key><dict><key>access_token</key><string>'+fake+'</string></dict></dict></dict></plist>';
 const a=await scan(['resources/sample.plist',data]);
 const b=await scan(['resources/sample.plist',data.replace('access_token','tag')]);
 assert.equal(hit(a,'cred-discord-plist')?.rule.tier,'amber');
 assert.equal(a.verdict.level,'amber');
 assert.equal(hit(b,'cred-discord-plist'),undefined);
 assert.ok(!JSON.stringify(engine.buildSubmissionReport(a)).includes(fake));
});
test('a downloaded truncated archive never looks fully scanned',async()=>{
 const a=await scan(['assets/notes.txt','ordinary text']);
 const broken=Buffer.from([80,75,3,4,0,0,0,0,0,0,0,0]);
 await engine.mergeDownloaded(a,'[downloaded] damaged.jar',broken,'https://example.invalid/damaged.jar');
 const next=engine.finalizeScan(a.ctx);
 assert.ok(next.verdict.incomplete);
 assert.notEqual(next.verdict.level,'green');
});


function abstractLaunchProof(kind){
 const source=fs.readFileSync(path.join(__dirname,'../minecraft-mod-malware-checker.html'),'utf8');
 const parse=source.slice(source.indexOf('function ratTaintProof('),source.indexOf('function detectRAT('));
 const owner='fixture/Abstract', b='java/lang/ProcessBuilder', typ='Ljava/lang/ProcessBuilder;', pool=[null];
 const put=v=>(pool.push(v),pool.length-1), utf=s=>put({t:1,s});
 const ref=(o,n,d)=>put({t:10,i0:put({i0:utf(o)}),i1:put({i0:utf(n),i1:utf(d)})});
 const newBuilder=ref(b,'<init>','(Ljava/util/List;)V'),
       input=ref('java/net/Socket','getInputStream','()Ljava/io/InputStream;'),
       start=ref(b,'start','()Ljava/lang/Process;'),
       reader=ref(b,'command','()Ljava/util/List;'),
       helper=ref(owner,'helper','('+typ+')V'), clear=ref('java/util/List','clear','()V'), build=ref(owner,'build','(Ljava/net/Socket;)'+typ);
 const instr=(ops)=>ops.map(([name,a],pc)=>({name,args:a==null?[]:[a],pc}));
 const pending=[['new'],['dup'],['aload_0'],['invokevirtual',input],['invokespecial',newBuilder]];
 const ops=kind==='returned'?[['aload_0'],['invokestatic',build],['invokevirtual',start],['pop'],['return']]:
   kind==='mutated'?[...pending,['dup'],['invokevirtual',reader],['invokeinterface',clear],['invokevirtual',start],['pop'],['return']]:
   kind==='delegated'?[...pending,['invokestatic',helper],['return']]:
   kind==='getter'?[...pending,['dup'],['invokevirtual',reader],['pop'],['invokevirtual',start],['pop'],['return']]:
   [...pending,['pop'],['return']];
 const methods=[{name:'outer',desc:'(Ljava/net/Socket;)V',access:8,code:instr(ops)},
  {name:'helper',desc:'('+typ+')V',access:8,code:instr([['aload_0'],['invokevirtual',start],['pop'],['return']])},
  {name:'build',desc:'(Ljava/net/Socket;)'+typ,access:8,code:instr([...pending,['areturn']])}];
 const igArgDescs=d=>d.slice(1,d.indexOf(')')).match(/\[*L[^;]+;|\[*[ZBCSIJFD]/g)||[];
 const fn=require('node:vm').runInNewContext(parse+'\n;ratTaintProof',{
  parseClassFull:()=>({thisClass:owner,methods,pool}),insOf:m=>m.code,igArgDescs,igRet:d=>d.split(')')[1]
 });
 return fn({entries:[{ftype:'class',parsedBytecode:true,bytes:[],name:owner+'.class',
   invokes:[{owner:'java/net/Socket',name:'getInputStream'},{owner:b,name:'start'}]}]});
}
test('abstract process tracking retains a verified command passed to a helper that starts it',()=>{
 assert.ok(abstractLaunchProof('delegated'));
 assert.ok(abstractLaunchProof('returned'));
 assert.equal(abstractLaunchProof('unused'),null);
});
test('reading the command is not replacement in abstract flow tracking',()=>{
 assert.ok(abstractLaunchProof('getter'));
 assert.equal(abstractLaunchProof('mutated'),null);
});
test('standalone fetched plist retains the same typed Review without disclosing its value',async()=>{
 const data='<plist><dict><key>DiscordAccessToken</key><string>'+fake+'</string></dict></plist>';
 const r=await scan(['assets/notes.txt','ordinary text']);
 assert.equal(await engine.mergeDownloaded(r,'[downloaded] settings.plist',Buffer.from(data),'https://example.invalid/settings.plist'),true);
 const next=engine.finalizeScan(r.ctx);
 assert.equal(hit(next,'cred-discord-plist')?.rule.tier,'amber');
 assert.equal(next.verdict.level,'amber');
 assert.ok(!JSON.stringify(engine.buildSubmissionReport(next)).includes(fake));
});
