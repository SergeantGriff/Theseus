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
const diagnostic=(windows='where fixture',unix='which fixture',stdout=true)=>metadataClass(child,'java/lang/Object','read','()V',9,({cls,str,ref})=>{
 const ctor=(o,d)=>op(0xb7,ref(o,'<init>',d)),clazz='java/lang/ProcessBuilder';
 const build=w=>join(op(0xbb,cls(clazz)),[0x59,6],op(0xbd,cls('java/lang/String')),
  ...w.map((s,i)=>[0x59,3+i,0x12,str(s),0x53]),ctor(clazz,'([Ljava/lang/String;)V'));
 const a=build(['cmd.exe','/c',windows]),b=build(['/bin/sh','-c',unix]);
 const buffered='java/io/BufferedReader',stream='java/io/InputStreamReader';
 return join([3],op(0x99,a.length+6),a,op(0xa7,b.length+3),b,[0x4b,0x2a],
  op(0xb6,ref(clazz,'start','()Ljava/lang/Process;')),[0x4c],op(0xbb,cls(buffered)),[0x59],op(0xbb,cls(stream)),[0x59,0x2b],
  op(0xb6,ref('java/lang/Process',stdout?'getInputStream':'unknown','()Ljava/io/InputStream;')),
  ctor(stream,'(Ljava/io/InputStream;)V'),ctor(buffered,'(Ljava/io/Reader;)V'),[0x4d,0x2c],
  op(0xb6,ref(buffered,'readLine','()Ljava/lang/String;')),[0x57,0xb1]);
});
test('paired shell lookups and environment reads still warn; mismatched jobs or stdout do not qualify',async()=>{
 const run=p=>analyze(new File([archive({'fabric.mod.json':'{"schemaVersion":1,"id":"test","version":"1"}','fixture/Diagnostic.class':p})],'fixture.jar'),()=>{});
 const flag=r=>r.findings.find(f=>f.rule.id==='exec-powershell');
 for(const cls of [diagnostic(),diagnostic('echo %FIXTURE_HOME%','echo $FIXTURE_HOME')]){
  const r=await run(cls);assert.equal(r.verdict.level,'amber');assert.equal(flag(r).rule.tier,'amber');
  assert.match(flag(r).hits[0].v,/environment expansion remains a risk/);
 }
 for(const cls of [diagnostic('where fixture','which different'),diagnostic('where fixture','which fixture',false),diagnostic('echo %FIXTURE_HOME%','echo $OTHER_HOME')])
  assert.equal(flag(await run(cls)).rule.tier,'red');
});
