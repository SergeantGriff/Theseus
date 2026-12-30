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
test('downloaded entries retain unique names; the first label and extensions stay unchanged', async()=>{
 const r=await scan(['assets/notes.txt','ordinary text']);
 for(const d of ['one','two']){
   assert.equal(await engine.mergeDownloaded(r,'[downloaded] info.jar',zip([['notes.txt','ordinary '+d]]),'https://'+d+'.invalid/info.jar'),true);
 }
 const labels=r.ctx.entries.filter(e=>e.name.endsWith('notes.txt')&&e.name.startsWith('[downloaded]')).map(e=>e.name);
 assert.equal(labels.length,2);
 assert.equal(new Set(labels).size,2);
 assert.equal(labels[0],'[downloaded] info.jar ▸ notes.txt');
 assert.match(labels[1],/\.jar ▸ notes\.txt$/);
});

test('typed structural assessment is identical for local and downloaded settings', async()=>{
 const body=JSON.stringify({preferences:{algorithm:'rx/0',pools:[{host:'fixture.invalid',port:9001}]}},null,2);
 const local=await scan(['settings.json',body]);
 const parent=await scan(['assets/notes.txt','ordinary text']);
 const inspect=async(name,text)=>{
   await engine.mergeDownloaded(parent,name,Buffer.from(text),'https://fixture.invalid/'+name);
   return engine.finalizeScan(parent.ctx);
 };
 assert.ok(hit(local,'miner-wallet-cfg'));
 assert.ok(hit(await inspect('[downloaded] settings.json',body),'miner-wallet-cfg'));
 const separate=JSON.stringify({display:{algorithm:'rx/0'},server:{pool:{host:'fixture.invalid',port:9001}}},null,2);
 const result=await inspect('[downloaded] other.json',separate);
 assert.equal(hit(result,'miner-wallet-cfg').hits.some(h=>h.s.endsWith('other.json')),false);
});

test('a rescan replaces the previous per-file tier',()=>{
 const e={name:'example.txt'};
 const ctx={entries:[e]};
 engine.computeFileTiers(ctx,[{rule:{tier:'amber'},hits:[{s:e.name}]}]);
 assert.equal(engine.fileTier(e),'amber');
 engine.computeFileTiers(ctx,[]);
 assert.equal(engine.fileTier(e),'info');
});

test('same-rule evidence retains attribution for every file without changing score deduplication',()=>{
 const text='class Example { [System.Runtime.InteropServices.DllImport("ntdll.dll", EntryPoint = "LdrLoadDll")] static extern int Binding(); }';
 const make=name=>({name,source:text,text,ftype:'dotnet-src',strings:[text],invokes:[],recovered:[]});
 const entries=['mods/a.jar ▸ A.cs','mods/b.jar ▸ B.cs'].map(make);
 const ctx={entries,modJars:['mods/a.jar','mods/b.jar']};
 const r=engine.finalizeScan(ctx);
 const f=hit(r,'dll-reflective');
 assert.equal(f.hits.length,1);
 engine.computeFileTiers(ctx,r.findings);
 assert.deepEqual(entries.map(e=>engine.fileTier(e)),['amber','amber']);
});

test('an independent archive retains its own package reachability context during refresh',()=>{
 // Abstract, non-runnable class records exercise package/loader ownership.
 const module=(name)=>({name,ftype:'text',source:'{"entrypoints":{"main":["demo.original.Main"]}}',text:''});
 const klass=(name)=>({name,ftype:'class',text:'',strings:[],invokes:[]});
 const primary=module('fabric.mod.json'), main=klass('demo/original/Main.class');
 const extra=klass('[downloaded] helper.jar ▸ extras/Independent.class');
 const ctx={entries:[primary,main,extra],downloadScopes:new Map([[extra,'[downloaded] helper.jar']])};
 assert.equal(engine.activeCode(ctx).dormant.has(extra),false);
});

test('settings arrays with coherent records are assessed without combining siblings',async()=>{
 const pool={host:'fixture.invalid',port:9001};
 const yes=await scan(['settings.json','  '+JSON.stringify([{algorithm:'rx/0',pool}])]);
 const no=await scan(['settings.json',JSON.stringify([{algorithm:'rx/0'},{pool}])]);
 assert.equal(hit(yes,'miner-wallet-cfg')?.rule.tier,'orange');
 assert.equal(hit(no,'miner-wallet-cfg'),undefined);
});
test('different XML fields can share a normalized spelling without dropping typed evidence',async()=>{
 const data='<plist><dict><key>title-style</key><string>one</string><key>title_style</key><string>two</string><key>DiscordAccessToken</key><string>'+fake+'</string></dict></plist>';
 const a=await scan(['settings.plist',data]);
 assert.equal(hit(a,'cred-discord-plist')?.rule.tier,'amber');
 assert.ok(!JSON.stringify(engine.buildSubmissionReport(a)).includes(fake));
});
test('a native import declaration for a memory API is review-only; a comment is not a declaration',async()=>{
 const binding='using System.Runtime.InteropServices; class Example { [DllImport("kernel32.dll", EntryPoint = "VirtualAlloc")] static extern int Binding(); }';
 const source=await scan(['src/Binding.cs',binding]);
 const comment=await scan(['src/Binding.cs','// '+binding]);
 assert.equal(hit(source,'fileless-mem')?.rule.tier,'amber');
 assert.equal(hit(comment,'fileless-mem'),undefined);
});
test('review-only evidence does not corroborate an unrelated red-tier marker',()=>{
 const base={rule:{id:'src-ci-secrets',tier:'red'},hits:[{s:'workflow.yml'}]};
 const passive={rule:{id:'fileless-mem',tier:'amber',inert:true},hits:[{s:'Binding.cs'}]};
 const clear=engine.score([base],[],false,null), combined=engine.score([base,passive],[],false,null);
 assert.notEqual(clear.level,'red');
 assert.equal(combined.level,clear.level);
 assert.equal(combined.score,clear.score);
});

test('an unavailable optional check does not hide findings from independent checks',async()=>{
 const source='class Example { [System.Runtime.InteropServices.DllImport("ntdll.dll", EntryPoint = "LdrLoadDll")] static extern int Binding(); }';
 const result=await scan(['src/Binding.cs',source]);
 const optional={id:'optional-fixture',tier:'amber',fn(){throw new Error('fixture unavailable');}};
 engine.HEUR.push(optional);
 try{
   const r=engine.finalizeScan(result.ctx);
   assert.ok(hit(r,'dll-reflective'));
   assert.equal(r.verdict.incomplete,true);
 }finally{engine.HEUR.pop();}
 assert.ok(!engine.finalizeScan(result.ctx).verdict.incomplete);
});
test('saturated findings still attach to the remaining files without expanding the displayed evidence',()=>{
 const med='class Example { [System.Runtime.InteropServices.DllImport("ntdll.dll", EntryPoint = "LdrLoadDll")] static extern int Binding(); }';
 const entries=Array.from({length:85},(_,i)=>({name:'bundle'+i+'.jar ▸ Binding.cs',source:med,text:med,ftype:'dotnet-src',strings:[med],invokes:[],recovered:[]}));
 const ctx={entries};
 const r=engine.finalizeScan(ctx);
 assert.equal(hit(r,'dll-reflective').hits.length,1);
 engine.computeFileTiers(ctx,r.findings);
 assert.equal(entries.filter(x=>engine.fileTier(x)==='amber').length,85);
});
