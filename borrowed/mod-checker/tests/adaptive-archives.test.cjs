const { test }=require('node:test');
const assert=require('node:assert/strict');
const { analyze, archiveModelNumeric, archiveBudget, readEntry, parseZip }=require('./scanner-harness.cjs')();
function jar(items) {
  const locals = [], central = [];
  let offset = 0;
  for (const [filename, data] of items) {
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

test('archive limits adapt to available memory and keep a hard ceiling',()=>{
 const low=archiveBudget(1024*1024,1024), high=archiveBudget(150*1024*1024,8192);
 assert.ok(low.maxEntries<high.maxEntries&&high.maxEntries>95063);
 assert.ok(low.maxUnpacked<high.maxUnpacked&&high.maxUnpacked<=1536*1024*1024);
 assert.ok(high.maxEntry<high.maxUnpacked);
});
test('a real data pack is inspected rather than rejected, with an explicit data pack marker',async()=>{
 const f=new File([jar([['pack.mcmeta',Buffer.from('{"pack":{"pack_format":18,"description":"Fixture"}}')],['data/example/tags/items/demo.json',Buffer.from('{"values":[]}')]])],'fixture.zip');
 const r=await analyze(f,()=>{});
 assert.ok(r.ctx.assetPack);
 assert.ok(!r.verdict.incomplete);
});
test('bounded read refuses an ordinary entry bigger than remaining budget',async()=>{
 const b=jar([['sample.txt',Buffer.alloc(2048,65)]]);
 const e=parseZip(b)[0];
 await assert.rejects(()=>readEntry(b,e,1024),{archiveLimit:true});
 assert.equal((await readEntry(b,e,4096)).length,2048);
});
test('archive budget omissions cannot produce a clean verdict, and late code is prioritized',async()=>{
 const entries=Array.from({length:18},(_,i)=>['assets/example/texture-'+i+'.txt',Buffer.from('sample')]);
 entries.push(['src/Example.java',Buffer.from('class Example {}')]);
 const r=await analyze(new File([jar(entries)],'small.jar'),()=>{},{archiveBudget:{maxEntries:4}});
 assert.ok(r.ctx.entries.some(e=>e.name==='src/Example.java'));
 assert.ok(r.ctx.truncatedTree);
 assert.ok(r.verdict.incomplete);
 assert.notEqual(r.verdict.level,'green');
});
test('a mod with pack.mcmeta and assets is not mislabeled as a data pack',async()=>{
 const f=new File([jar([['pack.mcmeta',Buffer.from('{"pack":{"pack_format":18,"description":"Fixture"}}')],['fabric.mod.json',Buffer.from('{"schemaVersion":1,"id":"native-test","version":"1.0"}')],['assets/example/texture.txt',Buffer.from('abc')],['Example.java',Buffer.from('class Example {}')]])],'normal.jar');
 const r=await analyze(f,()=>{});
 assert.equal(r.ctx.assetPack,false);
});
test('a capable device permits many lightweight entries without an arbitrary early cutoff',()=>{
 const high=archiveBudget(245*1024*1024,6000);
 assert.ok(high.maxEntries>=194703);
 assert.ok(high.maxRetained<=1536*1024*1024);
});
test('charge actual retained scan data even when entry and unpack budgets are not reached',async()=>{
 const entries=[['src/Example.java',Buffer.from('class Example {}')],...Array.from({length:50},(_,i)=>['assets/example/texture-'+i+'.txt',Buffer.from('sample')])];
 const r=await analyze(new File([jar(entries)],'retention.jar'),()=>{},{archiveBudget:{maxRetained:3600}});
 assert.ok(r.ctx.truncatedTree&&r.ctx.archiveIssues);
 assert.ok(r.ctx.notes.some(n=>/retained analysis memory/.test(n)));
 assert.ok(r.verdict.incomplete);
});
test('only numeric geometry records skip costly decode probes',()=>{
 assert.equal(archiveModelNumeric('v -12.3 0.4 0.8'),true);
 assert.equal(archiveModelNumeric('f 1/2/3 4/5/6 7/8/9'),true);
 assert.equal(archiveModelNumeric('Kd 0.4 0.5 1'),true);
 assert.equal(archiveModelNumeric('v 0 0 0 extra data'),false);
 assert.equal(archiveModelNumeric('map_Kd assets/texture.png'),false);
});
