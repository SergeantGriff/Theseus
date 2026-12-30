const {test}=require('node:test'),assert=require('node:assert/strict');
const {analyze}=require('./scanner-harness.cjs')();
const word=x=>Buffer.from([x>>8,x&255]),long=x=>Buffer.from([0,0,x>>8,x&255]);
const join=(...x)=>Buffer.concat(x.map(a=>Buffer.isBuffer(a)?a:Buffer.from(a)));
const op=(n,x)=>join([n],word(x));
const child='fixture/DiskQuery',parent='fixture/JobReader',desc='([Ljava/lang/String;)Ljava/io/BufferedReader;';
function metadataClass(owner,base,method,descriptor,access,make){
 const cp=[],add=x=>(cp.push(x),cp.length),u=s=>add(join([1],word(Buffer.byteLength(s)),Buffer.from(s)));
 const cls=s=>add(join([7],word(u(s)))),str=s=>add(join([8],word(u(s))));
 const ref=(o,n,d)=>add(join([10],word(cls(o)),word(add(join([12],word(u(n)),word(u(d)))))));
 const name=cls(owner),superName=cls(base),m=u(method),d=u(descriptor),ca=u('Code');
 const program=make({cls,str,ref}),attr=join(word(8),word(3),long(program.length),program,word(0),word(0));
 // Non-executing class-file test input for the scanner; never loaded by a JVM.
 return join([0xca,0xfe,0xba,0xbe,0,0,0,52],word(cp.length+1),...cp,word(33),word(name),word(superName),
   word(0),word(0),word(1),word(access),word(m),word(d),word(1),word(ca),long(attr.length),attr,word(0));
}
function archive(files){
 const local=[],central=[];let offset=0;
 for(const [path,data] of Object.entries(files)){
  const name=Buffer.from(path),body=Buffer.from(data),l=Buffer.alloc(30),c=Buffer.alloc(46);
  l.writeUInt32LE(0x04034b50);c.writeUInt32LE(0x02014b50);
  l.writeUInt16LE(name.length,26);c.writeUInt16LE(name.length,28);c.writeUInt32LE(offset,42);
  for(const v of [18,22])l.writeUInt32LE(body.length,v);
  for(const v of [20,24])c.writeUInt32LE(body.length,v);
  local.push(l,name,body);central.push(c,name);offset+=l.length+name.length+body.length;
 }
 const e=Buffer.alloc(22);e.writeUInt32LE(0x06054b50);
 e.writeUInt16LE(central.length/2,8);e.writeUInt16LE(central.length/2,10);
 e.writeUInt32LE(central.reduce((n,b)=>n+b.length,0),12);e.writeUInt32LE(offset,16);
 return Buffer.concat([...local,...central,e]);
}
const fallback=(job='start',wrongPath=false)=>metadataClass(child,'java/lang/Object','open','(Ljava/io/File;Ljava/io/File;)V',1,({cls,str,ref})=>{
 const rt=op(0xb8,ref('java/lang/Runtime','getRuntime','()Ljava/lang/Runtime;')),
   ab=op(0xb6,ref('java/io/File','getAbsolutePath','()Ljava/lang/String;')),
   desktop=op(0xb8,ref('java/awt/Desktop','getDesktop','()Ljava/awt/Desktop;'));
 return join(desktop,[wrongPath?0x2c:0x2b],op(0xb6,ref('java/awt/Desktop','open','(Ljava/io/File;)V')),
   rt,[8],op(0xbd,cls('java/lang/String')),
   ...['cmd','/c',job,'""'].map((v,i)=>[0x59,3+i,0x12,str(v),0x53]),
   [0x59,7,0x2b],ab,[0x53],op(0xb6,ref('java/lang/Runtime','exec','([Ljava/lang/String;)Ljava/lang/Process;')),[0x57,0xb1]);
});
test('a matched desktop-open fallback retains Review, unrelated paths and other jobs do not qualify',async()=>{
 const run=p=>analyze(new File([archive({'fabric.mod.json':'{"schemaVersion":1,"id":"test","version":"1"}','fixture/Fallback.class':p})],'fixture.jar'),()=>{});
 const flag=r=>r.findings.find(f=>f.rule.id==='exec-powershell');
 const r=await run(fallback());assert.equal(r.verdict.level,'amber');assert.equal(flag(r).rule.tier,'amber');
 assert.match(flag(r).hits[0].v,/unverified path/);
 assert.equal(flag(await run(fallback('unknown'))).rule.tier,'red');
 assert.equal(flag(await run(fallback('start',true))).rule.tier,'red');
});
