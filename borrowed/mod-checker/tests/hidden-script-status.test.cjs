const {test}=require('node:test'),assert=require('node:assert/strict');
const {deflateRawSync,crc32}=require('node:zlib');
const {analyze}=require('./scanner-harness.cjs')();

const u2=n=>[n>>8,n&255],u4=n=>[n>>>24,n>>>16&255,n>>>8&255,n&255];
function inertClass(mode){
  const a=[],add=x=>(a.push(x),a.length),utf=x=>add([1,...u2(Buffer.byteLength(x)),...Buffer.from(x)]),
    clazz=s=>add([7,...u2(utf(s))]),name='fixture/Status',display='Applying Nashorn fix',
    str=add([8,...u2(utf(display))]),me=clazz(name),base=clazz('java/lang/Object'),
    ref=(o,n,d,t)=>add([t,...u2(clazz(o)),...u2(add([12,...u2(utf(n)),...u2(utf(d))]))]),
    log='org/apache/logging/log4j/Logger',fld=ref(name,'log','L'+log+';',9),desc='(Ljava/lang/String;)V',
    sink=ref(mode==='wrong-owner'?'fixture/Unknown':log,'info',desc,11),
    engine='javax/script/ScriptEngine',engineCall=mode==='engine'?ref('javax/script/ScriptEngineManager','getEngineByName','(Ljava/lang/String;)L'+engine+';',10):0,
    fieldName=utf('log'),fieldDesc=utf('L'+log+';'),fn=utf('status'),v=utf('()V'),codeName=utf('Code');
  const bodies=[0xb2,...u2(fld),0x12,str,0xb9,...u2(sink),2,0,0xb1];
  if(mode==='engine')bodies.splice(bodies.length-1,0,0x01,0x12,str,0xb6,...u2(engineCall),0x57);
  if(mode==='mixed')bodies.splice(bodies.length-1,0,0x12,str,0x57);
  const code=[0,3,0,0,...u4(bodies.length),...bodies,0,0,0,0];
  return Buffer.from([0xca,0xfe,0xba,0xbe,0,0,0,52,...u2(a.length+1),...a.flat(),0,33,...u2(me),...u2(base),
    0,0,0,1,0,8,...u2(fieldName),...u2(fieldDesc),0,0,0,1,0,9,...u2(fn),...u2(v),0,1,...u2(codeName),...u4(code.length),...code,0,0]);
}

function pack(items){
  const local=[],central=[];let offset=0;
  for(const [key,data,stored] of items){
    const n=Buffer.from(key), body=stored?data:deflateRawSync(data), l=Buffer.alloc(30),c=Buffer.alloc(46);
    l.writeUInt32LE(0x04034b50);c.writeUInt32LE(0x02014b50);
    l.writeUInt16LE(stored?0:8,8);c.writeUInt16LE(stored?0:8,10);
    l.writeUInt32LE(crc32(data),14);c.writeUInt32LE(crc32(data),16);
    l.writeUInt32LE(body.length,18);c.writeUInt32LE(body.length,20);
    l.writeUInt32LE(data.length,22);c.writeUInt32LE(data.length,24);
    l.writeUInt16LE(n.length,26); c.writeUInt16LE(n.length,28);c.writeUInt32LE(offset,42);
    local.push(l,n,body);central.push(c,n);offset+=l.length+n.length+body.length;
  }
  const e=Buffer.alloc(22);e.writeUInt32LE(0x06054b50);e.writeUInt16LE(items.length,8);e.writeUInt16LE(items.length,10);
  e.writeUInt32LE(central.reduce((s,b)=>s+b.length,0),12);e.writeUInt32LE(offset,16);
  return Buffer.concat([...local,...central,e]);
}

async function scan(mode,more=[]){
  const result=await analyze(new File([pack([['fixture/Status.class',inertClass(mode)],...more])],'fixture.jar'),()=>{});
  assert.equal(!!result.verdict.incomplete,false);
  return result.findings.find(f=>f.rule.id==='h-hidden-code');
}
test('complete bytecode with a script-engine status word used only as a log message does not report engine execution',async()=>{
  assert.equal(await scan('known'),undefined);
  assert.equal((await scan('mixed'))?.rule.tier,'amber');
  assert.equal((await scan('wrong-owner'))?.rule.tier,'amber');
});
test('actual engine reference and unrelated unknown raw hit remain flagged alongside the status message',async()=>{
  assert.equal((await scan('engine'))?.rule.tier,'amber');
  assert.equal((await scan('known',[['opaque.dat',Buffer.from('\0Nashorn\0'),true]]))?.rule.tier,'amber');
});
