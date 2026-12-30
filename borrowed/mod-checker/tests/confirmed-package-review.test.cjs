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
const pkg=(approved=true,dynamic=false)=>metadataClass(child,'java/lang/Object','choose','()V',9,({cls,str,ref})=>{
 const result=join([1,1,1,5,4],op(0xb8,ref('javax/swing/JOptionPane','showConfirmDialog','(Ljava/awt/Component;Ljava/lang/Object;Ljava/lang/String;II)I')),
   [0x3b,0x1a,approved?0x99:0x9a,0,4,0xb1]);
 const literal=['cmd.exe','/c','start','cmd.exe','/k','winget','install','--id=Fixture.Proven','-e'];
 return join(result,op(0xbb,cls('java/lang/ProcessBuilder')),[0x59,0x10,9],op(0xbd,cls('java/lang/String')),
  ...literal.map((s,i)=>join([0x59],i<6?[3+i]:[0x10,i],i===7&&dynamic?[0x2a]:[0x12,str(s)],[0x53])),
  op(0xb7,ref('java/lang/ProcessBuilder','<init>','([Ljava/lang/String;)V')),
  op(0xb6,ref('java/lang/ProcessBuilder','start','()Ljava/lang/Process;')),[0x57,0xb1]);
});
test('package installation is Review only on the actual affirmative prompt path with fixed arguments',async()=>{
 const run=async p=>analyze(new File([archive({'fabric.mod.json':'{"schemaVersion":1,"id":"test","version":"1"}','fixture/Installer.class':p})],'fixture.jar'),()=>{});
 const flag=r=>r.findings.find(f=>f.rule.id==='exec-powershell');
 const result=await run(pkg());
 assert.equal(flag(result).rule.tier,'amber');
 assert.equal(result.verdict.level,'amber');
 assert.match(flag(result).hits[0].v,/change installed software/);
 assert.equal(flag(await run(pkg(false))).rule.tier,'red');
 assert.equal(flag(await run(pkg(true,true))).rule.tier,'red');
});
