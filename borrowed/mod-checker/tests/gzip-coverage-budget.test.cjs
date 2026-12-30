const assert=require('node:assert/strict'),test=require('node:test'),zlib=require('node:zlib'),crypto=require('node:crypto');
const {archiveBudget,gzipNbtOutputLimit,extendNbtStrings,decodeCompressedForScan,archiveErrorReason}=require('./scanner-harness.cjs')();
const M=1024*1024;
test('structure-gzip extension is bounded by actual working headroom and caller limits',()=>{
 const cap=archiveBudget(45*M,3800);
 assert.equal(cap.maxEntry,160*M);
 assert.ok(cap.maxGzipNbt>cap.maxEntry && cap.maxGzipNbt<=384*M);
 assert.equal(gzipNbtOutputLimit({...cap,unpacked:0,retained:0}),cap.maxGzipNbt);
 assert.equal(gzipNbtOutputLimit({...cap,unpacked:cap.maxUnpacked-172*M,retained:0}),172*M);
 assert.equal(gzipNbtOutputLimit({...cap,unpacked:cap.maxUnpacked-36*M,retained:0}),36*M);
 assert.equal(gzipNbtOutputLimit({...cap,unpacked:0,retained:cap.maxRetained-543*M}),181*M);
 assert.equal(gzipNbtOutputLimit({...cap,unpacked:0,retained:cap.maxRetained-10*M}),160*M);
 const constrained=archiveBudget(45*M,1024,{maxEntry:123*M,maxUnpacked:190*M});
 assert.equal(constrained.maxEntry,constrained.maxGzipNbt);
 assert.equal(gzipNbtOutputLimit({...constrained,unpacked:0,retained:0}),constrained.maxEntry);
});
const b=Buffer.concat(Array.from({length:7000},(_,i)=>crypto.createHash('sha256').update('inert bytes '+i).digest()));
test('growing gzip buffer returns the full CRC-verified stream without trusting advertised sizes',async()=>{
 const gz=zlib.gzipSync(b);
 assert.deepEqual(Buffer.from(await decodeCompressedForScan(gz,b.length,'gzip',true)),b);
 await assert.rejects(decodeCompressedForScan(gz,b.length-1,'gzip',true),e=>e.archiveLimit&&/decoded at least/.test(e.message));
 assert.equal((await decodeCompressedForScan(zlib.gzipSync(Buffer.alloc(0)),100,'gzip',true)).length,0);
});
test('corrupt or unfinished gzip continues to block complete coverage and supplies a usable reason',async()=>{
 const gz=zlib.gzipSync(Buffer.from('inert input'));
 const corrupt=Buffer.from(gz); corrupt[corrupt.length-8]^=1;
 for(const file of [corrupt,gz.subarray(0,gz.length-2),Buffer.concat([gz,Buffer.from('unexpected')])]){
  await assert.rejects(decodeCompressedForScan(file,65536,'gzip',true),e=>!e.archiveLimit&&archiveErrorReason(e).length>0);
 }
 assert.equal(archiveErrorReason({message:'',code:'Z_BUF_ERROR',cause:{message:'Unexpected EOF'}}),'Z_BUF_ERROR (Unexpected EOF)');
});
function storedArchive(items){
  let off=0;const locals=[],central=[];
  for(const [name,val] of items){
    const n=Buffer.from(name),data=Buffer.from(val),l=Buffer.alloc(30),c=Buffer.alloc(46);
    l.writeUInt32LE(0x04034b50);c.writeUInt32LE(0x02014b50);
    l.writeUInt32LE(data.length,18);l.writeUInt32LE(data.length,22);l.writeUInt16LE(n.length,26);
    c.writeUInt32LE(data.length,20);c.writeUInt32LE(data.length,24);c.writeUInt16LE(n.length,28);c.writeUInt32LE(off,42);
    off+=30+n.length+data.length;locals.push(l,n,data);central.push(c,n);
  }
  const end=Buffer.alloc(22);end.writeUInt32LE(0x06054b50);end.writeUInt16LE(items.length,8);end.writeUInt16LE(items.length,10);
  end.writeUInt32LE(central.reduce((n,p)=>n+p.length,0),12);end.writeUInt32LE(off,16);return Buffer.concat([...locals,...central,end]);
}
function nbtResource(n,extra=''){
  // Real NBT containing an inert byte array and, optionally, a display string.
  const header=Buffer.from([10,0,0,7,0,4,98,105,116,115,0,0,0,0]);
  header.writeUInt32BE(n,10);
  const str=Buffer.from(extra), tag=Buffer.from([8,0,4,110,111,116,101,0,str.length]);
  return zlib.gzipSync(Buffer.concat([header,Buffer.alloc(n),...(extra?[tag,str]:[]),Buffer.from([0])]));
}
test('extended range walks find tail strings, keep original evidence, and report exhausted limits',async()=>{
  const corpus=Buffer.concat([Buffer.from('retained-text\0'),Buffer.alloc(400000),Buffer.from('additional-ASCII\0\0'),
    Buffer.from('wide-static-evidence\0','utf16le')]), prior=['retained-text','retained-text'];
  const normal={maxEntry:256000,maxGzipNbt:1000000,maxRetained:8000000,retained:0};
  const complete=await extendNbtStrings(corpus,prior,normal);
  assert.equal(complete.scanned,corpus.length);
  assert.equal(complete.reason,'');
  assert.deepEqual(Array.from(complete.strings),[...prior,'additional-ASCII','wide-static-evidence']);
  const limited=await extendNbtStrings(corpus,prior,{...normal,maxGzipNbt:1000,largeNbtSigScanned:0});
  assert.equal(limited.scanned,1000);
  assert.match(limited.reason,/byte inspection budget/);
  const stringLimited=await extendNbtStrings(corpus,prior,{...normal,largeNbtSigScanned:0,maxRetained:64});
  assert.match(stringLimited.reason,/string retention budget/);
});
test('valid NBT over the ordinary cap can finish, and aggregate scan headroom still forces honest partial coverage',async()=>{
  const {analyze}=require('./scanner-harness.cjs')(),name='data/test/structures/sample.nbt';
  const scan=(items)=>{const b=storedArchive([['fabric.mod.json','{"id":"fixture","version":"1","schemaVersion":1}'],...items]);
    return analyze(new File([b],'fixture.jar'),()=>{},{memoryMiB:384});};
  const small=await scan([[name,nbtResource(5000)]]);
  assert.equal(!!small.verdict.incomplete,false);
  // The synthetic 384 MiB device retains the ordinary 24 MiB limit; NBT can use ~48 MiB.
  // A harmless obfuscator marker at the very end proves the old 6 MiB sample was extended.
  const data=nbtResource(24*M+2400,'Zelix KlassMaster');
  const large=await scan([[name,data]]);
  assert.ok(large.ctx.entries.some(e=>e.name===name+' ▸ '+name+'.decoded'));
  assert.ok(large.findings.some(f=>f.rule.id==='obf-zelix'));
  assert.equal(!!large.verdict.incomplete,false);
  const partial=await scan([[name,data],['data/test/structures/second.nbt',data]]);
  assert.ok(partial.verdict.incomplete);
  assert.equal(partial.verdict.sampledNbt,1);
  assert.equal(partial.ctx.truncatedTree,false);
  assert.ok(partial.ctx.notes.some(s=>s.includes('extended decoded-byte inspection budget reached')));
});
