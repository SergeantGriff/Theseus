const test=require('node:test'),assert=require('node:assert/strict'),zlib=require('node:zlib');
const {analyze}=require('./scanner-harness.cjs')();
function zip(items){
 let off=0;const l=[],c=[];
 for(let [name,data] of items){
  const n=Buffer.from(name);data=Buffer.from(data);const lh=Buffer.alloc(30),ch=Buffer.alloc(46);
  lh.writeUInt32LE(0x04034b50);ch.writeUInt32LE(0x02014b50);
  lh.writeUInt32LE(data.length,18);lh.writeUInt32LE(data.length,22);lh.writeUInt16LE(n.length,26);
  ch.writeUInt32LE(data.length,20);ch.writeUInt32LE(data.length,24);ch.writeUInt16LE(n.length,28);ch.writeUInt32LE(off,42);
  off+=30+n.length+data.length;l.push(lh,n,data);c.push(ch,n);
 }
 const end=Buffer.alloc(22);end.writeUInt32LE(0x06054b50);end.writeUInt16LE(items.length,8);end.writeUInt16LE(items.length,10);
 end.writeUInt32LE(c.reduce((a,b)=>a+b.length,0),12);end.writeUInt32LE(off,16);return Buffer.concat([...l,...c,end]);
}
const manifest=['fabric.mod.json','{"schemaVersion":1,"id":"format-proof","version":"1"}'];
const scan=(...items)=>analyze(new File([zip([manifest,...items])],'fixture.jar'),()=>{});
const match=(r,id)=>r.findings.find(x=>x.rule.id===id);
const table=Uint32Array.from({length:256},(_,i)=>{let v=i<<24;for(let k=0;k<8;k++)v=(v<<1)^((v>>>31)?0x04c11db7:0);return v>>>0;});
function page(seq,flags,packets){
 const content=Buffer.concat(packets),b=Buffer.alloc(27+packets.length+content.length);
 b.write('OggS');b[5]=flags;b.writeUInt32LE(23,14);b.writeUInt32LE(seq,18);b[26]=packets.length;
 packets.forEach((x,i)=>{b[27+i]=x.length});content.copy(b,27+packets.length);
 let crc=0;for(const x of b)crc=(crc<<8)^table[(crc>>>24)^x];b.writeUInt32LE(crc>>>0,22);return b;
}
function ogg(comment,lastMarker){
 const out=[page(0,2,[Buffer.from('\x01vorbis-setup')]),page(1,0,[Buffer.from('\x03vorbis-'+comment),Buffer.from('\x05vorbis-setup')])];
 const a=Buffer.alloc(240,0xce),body=Array(220).fill(a);
 out.push(page(2,0,[Buffer.from('audio-packet\x00zKm4\x00'),...body]));
 for(let i=3;i<=44;i++)out.push(page(i,i===44?4:0,i===44&&lastMarker?[...body,Buffer.from('\x00zkm4\x00')]:body));
 return Buffer.concat(out);
}
test('large Vorbis assets are checked to EOF, not just the retained browser sample',async()=>{
 const b=ogg('no watermark'),p='assets/fixture/sounds/audio.ogg';assert.ok(b.length>2000000);
 assert.equal(match(await scan([p,b]),'obf-zelix'),undefined);
 // Both alterations are beyond the original evidence region or in metadata.
 const corrupted=Buffer.from(b);corrupted[corrupted.length-3]^=1;
 const withMetadata=ogg('metadata ZKM4');assert.ok(match(await scan([p,withMetadata]),'obf-zelix'));
 assert.ok(match(await scan([p,Buffer.concat([b,Buffer.from('unconfirmed tail')])]),'obf-zelix'));
 assert.ok(match(await scan([p,corrupted]),'obf-zelix'));
});
const word='LOOPINGDISPLAYTEXT'.repeat(18),repeat='PAGEWORDS'.repeat(15)+'PAGEWRITER'+'PAGEWORDS'.repeat(14);
const int=n=>{let b=Buffer.alloc(4);b.writeInt32BE(n);return b};
const str=v=>{const b=Buffer.from(v),n=Buffer.alloc(2);n.writeUInt16BE(b.length);return Buffer.concat([n,b]);};
const named=(type,n,...v)=>Buffer.concat([Buffer.from([type]),str(n),...v]);
const end=Buffer.from([0]), compounds=n=>Buffer.concat([Buffer.from([10]),int(n)]), strings=n=>Buffer.concat([Buffer.from([8]),int(n)]);
function structure(options={}){
 const pages=named(9,'pages',strings(2),str(word),str(repeat)),
   item=Buffer.concat([named(10,'tag',pages,end),named(8,'id',str(options.id||'minecraft:writable_book')),end]);
 const other=options.mixed?named(8,'unrelated',str(word)):Buffer.alloc(0);
 const root=named(10,'',named(9,'blocks',compounds(1),named(10,'nbt',named(9,'Items',compounds(1),item),end),end),other,end);
 return zlib.gzipSync(options.trail?Buffer.concat([root,Buffer.from([1,2,3])]):root);
}
test('repeated display text is not a Base64 blob, in a book or anywhere else; real Base64 still is',async()=>{
 const p='data/fixture/structures/demo.nbt';
 // capital letters repeated over and over have none of Base64's mix of cases, digits and symbols
 assert.equal(match(await scan([p,structure()]),'sus-b64-blob'),undefined);
 for(const opt of [{id:'minecraft:chest'},{mixed:true},{trail:true}]){
  assert.equal(match(await scan([p,structure(opt)]),'sus-b64-blob'),undefined);
 }
 assert.equal(match(await scan(['a/arbitrary.bin',structure()]),'sus-b64-blob'),undefined);
 // a real Base64 run beside the same book is still found
 let seed=Buffer.from('fixture'),raw=[];for(let i=0;i<8;i++){seed=require('node:crypto').createHash('sha256').update(seed).digest();raw.push(seed);}
 const b64=Buffer.concat(raw).toString('base64');
 assert.ok(match(await scan([p,structure()],['a/blob.txt',Buffer.from('data='+b64)]),'sus-b64-blob'));
});
