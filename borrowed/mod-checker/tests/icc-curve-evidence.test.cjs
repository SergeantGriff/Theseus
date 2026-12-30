const test=require('node:test'),assert=require('node:assert/strict'),zlib=require('node:zlib'),crypto=require('node:crypto');
const {analyze}=require('./scanner-harness.cjs')();
const PNG=Buffer.from('89504e470d0a1a0a','hex');
const predictableBytes=(n,label)=>Buffer.concat(Array.from({length:Math.ceil(n/32)},(_,i)=>
  crypto.createHash('sha256').update(label+':'+i).digest())).subarray(0,n);
function chunk(type,data){
 const b=Buffer.alloc(data.length+12);b.writeUInt32BE(data.length);b.write(type,4);data.copy(b,8);
 let crc=0xffffffff;for(const x of b.subarray(4,-4)){crc^=x;for(let k=0;k<8;k++)crc=(crc>>>1)^((crc&1)?0xedb88320:0);}
 b.writeUInt32BE((crc^0xffffffff)>>>0,b.length-4);return b;
}
function zip(items){let off=0;let loc=[],cd=[];for(let [k,v] of items){
 const n=Buffer.from(k);v=Buffer.from(v);const l=Buffer.alloc(30),c=Buffer.alloc(46);l.writeUInt32LE(0x04034b50);c.writeUInt32LE(0x02014b50);
 l.writeUInt32LE(v.length,18);l.writeUInt32LE(v.length,22);l.writeUInt16LE(n.length,26);
 c.writeUInt32LE(v.length,20);c.writeUInt32LE(v.length,24);c.writeUInt16LE(n.length,28);c.writeUInt32LE(off,42);off+=30+n.length+v.length;
 loc.push(l,n,v);cd.push(c,n);}
 const end=Buffer.alloc(22);end.writeUInt32LE(0x06054b50);end.writeUInt16LE(items.length,8);end.writeUInt16LE(items.length,10);
 end.writeUInt32LE(cd.reduce((a,b)=>a+b.length,0),12);end.writeUInt32LE(off,16);return Buffer.concat([...loc,...cd,end]);
}
const manifest=['fabric.mod.json','{"schemaVersion":1,"id":"icc-fixture","version":"1"}'];
const scan=(...items)=>analyze(new File([zip([manifest,...items])],'fixture.jar'),()=>{});
const target='assets/example/store/28cbd17a', flags=(r)=>r.findings.find(v=>v.rule.id==='h-packed')?.hits.map(x=>x.s)||[];
function curve(n=1024, edit=0){
 const p=Buffer.alloc(12+2*n);p.write('curv');p.writeUInt32BE(n,8);
 for(let i=0;i<n;i++){
  const x=i/(n-1);let val=65535*(x<=0.04045?x/12.92:Math.pow((x+0.055)/1.055,2.4));
  p.writeUInt16BE(Math.floor(val+0.5)+(i===150?edit:0),12+2*i);
 }
 return p;
}
function icc(tags,{klass='mntr',padding=0,alias=true}={}){
 const files=[];let off=132+12*tags.length;
 const hdr=Buffer.alloc(off);hdr.writeUInt32BE(0x02100000,8);hdr.write(klass,12);hdr.write('RGB ',16);
 hdr.write('XYZ ',20);hdr.write('acsp',36);hdr.writeUInt32BE(tags.length,128);
 const offsets=new Map();
 tags.forEach(([name,b],i)=>{
  const at=132+i*12, prior=alias&&offsets.has(b);hdr.write(name,at);hdr.writeUInt32BE(prior?offsets.get(b):off,at+4);
  hdr.writeUInt32BE(b.length,at+8);
  if(!prior){offsets.set(b,off);files.push(b,Buffer.alloc((4-b.length%4)%4));off+=b.length+(4-b.length%4)%4;}
 });
 hdr.writeUInt32BE(off+padding,0);return Buffer.concat([hdr,...files,Buffer.alloc(padding,0x55)]);
}
function raster(profile,{duplicate=false,clip=0}={}){
 const h=Buffer.alloc(13);h.writeUInt32BE(64);h.writeUInt32BE(32,4);h[8]=8;h[9]=6;
 const pix=predictableBytes(257*32,'pixels');for(let r=0;r<32;r++)pix[r*257]=0;
 const u=zlib.deflateSync(profile),body=Buffer.concat([Buffer.from('Colour sample\x00\x00'),u.subarray(0,u.length-clip)]);
 const out=[PNG,chunk('IHDR',h),chunk('iCCP',body),chunk('IDAT',zlib.deflateSync(pix)),chunk('IEND',Buffer.alloc(0))];
 if(duplicate)out.splice(3,0,chunk('iCCP',body));return Buffer.concat(out);
}
test('arithmetically exact 16-bit RGB display curves are recognized without a filename or curve-size exemption',async()=>{
 for(const n of [1024,1333]){
  const c=curve(n),profile=icc([['rTRC',c],['gTRC',c],['bTRC',c]]);
  assert.deepEqual(Array.from(flags(await scan([target,raster(profile)]))),[]);
 }
});
test('unverified, almost matching or mislabeled curve data retains Review',async()=>{
 const changed=curve(1024,1);const c=curve();
 for(const profile of [icc([['rTRC',changed]]),icc([['priv',c]]),icc([['rTRC',c]],{klass:'link'})]){
  assert.ok(flags(await scan([target,raster(profile)])).includes(target));
 }
});
test('a valid standard curve cannot hide an unrelated opaque tag or archive entry',async()=>{
 const c=curve(),opaque=predictableBytes(3000,'separate opaque data'),encoded=Buffer.concat([Buffer.from('priv\0\0\0\0'),opaque]);
 assert.ok(flags(await scan([target,raster(icc([['rTRC',c],['priv',encoded]]))])).includes(target));
 assert.deepEqual(Array.from(flags(await scan([target,raster(icc([['rTRC',c]]))],['data/unknown.bin',opaque]))),['data/unknown.bin']);
});
test('truncated deflate, unresolved profile tail and duplicate ICC metadata remain Review',async()=>{
 const c=curve(),p=icc([['rTRC',c]]);
 for(const b of [raster(p,{clip:5}),raster(p,{duplicate:true}),raster(icc([['rTRC',c]],{padding:16}))]){
  assert.ok(flags(await scan([target,b])).includes(target));
 }
});
