const test=require('node:test'),assert=require('node:assert/strict'),zlib=require('node:zlib'),crypto=require('node:crypto');
const {analyze,RULES}=require('./scanner-harness.cjs')();
function zip(items){let off=0;let loc=[],cd=[];for(let [k,v] of items){
 const n=Buffer.from(k);v=Buffer.from(v);const l=Buffer.alloc(30),c=Buffer.alloc(46);l.writeUInt32LE(0x04034b50);c.writeUInt32LE(0x02014b50);
 l.writeUInt32LE(v.length,18);l.writeUInt32LE(v.length,22);l.writeUInt16LE(n.length,26);
 c.writeUInt32LE(v.length,20);c.writeUInt32LE(v.length,24);c.writeUInt16LE(n.length,28);c.writeUInt32LE(off,42);off+=30+n.length+v.length;
 loc.push(l,n,v);cd.push(c,n);}
 const end=Buffer.alloc(22);end.writeUInt32LE(0x06054b50);end.writeUInt16LE(items.length,8);end.writeUInt16LE(items.length,10);end.writeUInt32LE(cd.reduce((a,b)=>a+b.length,0),12);end.writeUInt32LE(off,16);return Buffer.concat([...loc,...cd,end]);}
const scan=(items)=>analyze(new File([zip([["fabric.mod.json",'{"schemaVersion":1,"id":"fixture","version":"1"}'],...items])],'fixture.jar'),()=>{}), has=(r,id)=>r.findings.some(f=>f.rule.id===id);
function pngChunk(type,data){const b=Buffer.alloc(data.length+12);b.writeUInt32BE(data.length);b.write(type,4);data.copy(b,8);let crc=0xffffffff;for(const x of b.subarray(4,-4)){crc^=x;for(let k=0;k<8;k++)crc=(crc>>>1)^((crc&1)?0xedb88320:0);}b.writeUInt32BE((crc^0xffffffff)>>>0,b.length-4);return b;}
function pngData(){const h=Buffer.alloc(13);h.writeUInt32BE(64);h.writeUInt32BE(32,4);h[8]=8;h[9]=6;
 const data=crypto.randomBytes(257*32);for(let r=0;r<32;r++)data[r*257]=0;return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),pngChunk('IHDR',h),pngChunk('IDAT',zlib.deflateSync(data)),pngChunk('IEND',Buffer.alloc(0))]);}
test('hash-addressed image is a decoded raster rather than encrypted; malformed and appended content stay review',async()=>{
 const b=pngData(),k='assets/a/cache/0123456',bad=Buffer.from(b);bad[22]^=1;
 assert.equal(has(await scan([[k,b]]),'h-packed'),false);
 for(const v of [bad,Buffer.concat([b,Buffer.from('unknown extra bytes')]),crypto.randomBytes(8800)])
   assert.ok(has(await scan([[k,v]]),'h-packed'));
});
test('translation button text cannot configure an obfuscator; retain actual config and unproven text',async()=>{
 const lang='assets/pkg/lang/en_us.json',r=await scan([[lang,'{\n"ui.title": "Wave crasher!"\n}']]);assert.equal(has(r,'src-obf-string-enc'),false);
 for(const [name,data] of [['build.gradle','configure { stringEncryption = true }'],[lang,'{\n"unparsed": true,\n"ui.title": "Wave crasher!"\n}']])
 assert.ok(has(await scan([[name,data]]),'src-obf-string-enc'));
});
test('reflection checks resolve JVM owner and distinguish identifier substrings from a real call or a literal',()=>{
 const r=RULES.find(x=>x.id==='exec-reflect-invoke'),owner='java/lang/reflect/Array',e={name:'App.class',ftype:'class',parsedBytecode:true,dataSet:new Set(),strings:['newInstance','getRuntimeMXBean'],invokes:[{owner,name:'newInstance',desc:'(Ljava/lang/Class;I)Ljava/lang/Object;'},{owner:'java/lang/management/ManagementFactory',name:'getRuntimeMXBean',desc:'()Lx;'}]},ctx={byName:new Map([[e.name,e]])};
 const ok=(match,fullLine)=>r.validate({src:e.name,match,fullLine},ctx);
 assert.equal(ok('getRuntime','getRuntimeMXBean'),false);assert.equal(ok('getRuntime','java.lang.management.ManagementFactory.getRuntimeMXBean java.lang.management.ManagementFactory/getRuntimeMXBean'),false);
 assert.equal(ok('newInstance','newInstance'),false);
 e.invokes.push({owner:'java/lang/reflect/Constructor',name:'newInstance',desc:'([Ljava/lang/Object;)Ljava/lang/Object;'});assert.equal(ok('newInstance','newInstance'),true);
 e.dataSet.add('getRuntimeMXBean');assert.equal(ok('getRuntime','getRuntimeMXBean'),true);
 e.parseError=true;assert.equal(ok('newInstance','newInstance'),true);
});
function oggPage(serial,seq,flags,packet){
 const b=Buffer.alloc(28+packet.length);b.write('OggS');b[5]=flags;b.writeUInt32LE(serial,14);b.writeUInt32LE(seq,18);b[26]=1;b[27]=packet.length;Buffer.from(packet).copy(b,28);
 let c=0;for(const x of b){c=(c^(x<<24))>>>0;for(let i=0;i<8;i++)c=(c<<1)^((c>>>31)?0x04c11db7:0);}b.writeUInt32LE(c>>>0,22);return b;
}
test('short watermark inside checksummed audio is not a Java obfuscator; metadata, corrupt or appended copies are not excused',()=>{
 const rule=RULES.find(x=>x.id==='obf-zelix'),hit=(buf)=>{
 const entry={name:'audio',bytes:new Uint8Array(buf)},c={byName:new Map([['audio',entry]])};return rule.validate({src:'audio',match:'ZKM3'},c);};
 const x=(header,body)=>Buffer.concat([oggPage(13,0,2,Buffer.concat([Buffer.from([1]),Buffer.from('vorbis-aa')])),oggPage(13,1,0,Buffer.concat([Buffer.from([3]),Buffer.from('vorbis'),Buffer.from(header)])),oggPage(13,2,0,Buffer.from([5,118,111,114,98,105,115])),oggPage(13,3,4,Buffer.from(body))]);
 const plain=x('comment','X-ZKM3-Y');assert.equal(hit(plain),false);const bad=Buffer.from(plain);bad[22]^=1;
 for(const f of [x('comment ZKM3','X-ZKM3-Y'),Buffer.concat([plain,Buffer.from('trailing')]),bad])assert.equal(hit(f),true);
});
