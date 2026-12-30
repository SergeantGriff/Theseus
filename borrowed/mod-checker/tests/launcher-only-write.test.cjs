const {test}=require('node:test'),assert=require('node:assert/strict');
const {analyze}=require('./scanner-harness.cjs')();
const word=x=>Buffer.from([x>>8,x&255]),long=x=>Buffer.from([0,0,x>>8,x&255]);
const join=(...x)=>Buffer.concat(x.map(a=>Buffer.isBuffer(a)?a:Buffer.from(a)));
const op=(n,x)=>join([n],word(x));
const shell='cmd',owner='fixture/ShellCapability';
function fixture(methods){
 const cp=[],add=x=>(cp.push(x),cp.length),u=s=>add(join([1],word(Buffer.byteLength(s)),Buffer.from(s)));
 const cls=s=>add(join([7],word(u(s)))),str=s=>add(join([8],word(u(s))));
 const ref=(o,n,d,t=10)=>add(join([t],word(cls(o)),word(add(join([12],word(u(n)),word(u(d)))))));
 const name=cls(owner),base=cls('java/lang/Object'),codeN=u('Code');
 const make=({name,desc,access,build})=>{
  const mn=u(name),md=u(desc),b=build({cls,str,ref}), attr=join(word(9),word(9),long(b.length),b,word(0),word(0));
  return join(word(access),word(mn),word(md),word(1),word(codeN),long(attr.length),attr);
 };
 const rows=methods.map(make);
 // Inert bytes for static parsing only. A JVM never loads the data.
 return new Uint8Array(join([0xca,0xfe,0xba,0xbe,0,0,0,52],word(cp.length+1),...cp,
   word(33),word(name),word(base),word(0),word(0),word(rows.length),...rows,word(0)));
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

const P='Ljava/nio/file/Path;',plant='example-installed.exe';
const create=(contents='fixture.ps1',additional=false,opaque=false)=>fixture([{
 name:'install',desc:'('+P+')V',access:9,build:({cls,str,ref})=>{
 const set=(v)=>join([0x2a,0x12,str(v)],op(0xb9,ref('java/nio/file/Path','resolve','(Ljava/lang/String;)'+P,11)),[2,0,0x4c]);
 const write=()=>join([opaque?0x2a:0x2b,3,0xbc,8,3],op(0xbd,cls('java/nio/file/OpenOption')),
   op(0xb8,ref('java/nio/file/Files','write','('+P+'[B[Ljava/nio/file/OpenOption;)'+P)),[0x57]);
 const b='java/lang/ProcessBuilder';
 return join([1,0x12,str('fixture-resource')],op(0xb6,ref('java/lang/Class','getResourceAsStream','(Ljava/lang/String;)Ljava/io/InputStream;')),[0x57],set(contents),write(),additional?join(set(plant),write()):[],op(0xbb,cls(b)),[0x59,4],
  op(0xbd,cls('java/lang/String')),[0x59,3,0x12,str(plant),0x53],op(0xb7,ref(b,'<init>','([Ljava/lang/String;)V')),
  op(0xb6,ref(b,'start','()Ljava/lang/Process;')),[0x57,0xb1]);
 }
}]);
const scan=b=>analyze(new File([archive({'fabric.mod.json':'{"schemaVersion":1,"id":"test","version":"1"}','fixture/ShellCapability.class':b})],'fixture.jar'),()=>{});
const drop=r=>r.findings.find(x=>x.rule.id==='drop-file-write');
test('compiled artifact write is bound to the actual destination, not a different launch operand',async()=>{
 const r=await scan(create());
 assert.ok(drop(r).hits.some(x=>x.v.includes('fixture.ps1')));
 assert.ok(drop(r).hits.every(x=>!x.v.includes(plant)));
 const mixed=await scan(create('fixture.ps1',true));
 assert.ok(drop(mixed).hits.some(x=>x.v.includes(plant)));
});

test('unproven writes retain their original warning while proven launcher operand is not blamed',async()=>{
 const r=await scan(create('fixture.ps1',false,true));
 assert.ok(drop(r).hits.some(x=>x.v.includes('fixture.ps1')));
 assert.ok(drop(r).hits.every(x=>!x.v.includes(plant)));
});
