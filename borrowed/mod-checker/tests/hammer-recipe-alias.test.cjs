const {test}=require('node:test'),assert=require('node:assert/strict');
const rule=require('./scanner-harness.cjs')(process.env.SCANNER_TEST_PATH).RULES.find(f=>f.id==='exec-powershell');
const word=x=>Buffer.from([x>>8,x&255]),long=x=>Buffer.from([0,0,x>>8,x&255]);
const join=(...x)=>Buffer.concat(x.map(a=>Buffer.isBuffer(a)?a:Buffer.from(a)));
const op=(n,x)=>join([n],word(x));
const shell='cmd',owner='fixture/ShellCapability';
function fixture(methods){
 const cp=[],boot=[],add=x=>(cp.push(x),cp.length),u=s=>add(join([1],word(Buffer.byteLength(s)),Buffer.from(s)));
 const cls=s=>add(join([7],word(u(s)))),str=s=>add(join([8],word(u(s))));
 const ref=(o,n,d,t=10)=>add(join([t],word(cls(o)),word(add(join([12],word(u(n)),word(u(d)))))));
 const dynamic=(recipe,desc)=>{
  const n='makeConcatWithConstants',factory=ref('java/lang/invoke/StringConcatFactory',n,'()V');
  const handle=add(join([15,6],word(factory))),args=word(str(recipe)),i=boot.length;
  boot.push(join(word(handle),word(1),args));
  return add(join([18],word(i),word(add(join([12],word(u(n)),word(u(desc)))))));
 };
 const name=cls(owner),base=cls('java/lang/Object'),codeN=u('Code'),bootN=u('BootstrapMethods');
 const make=({name,desc,access,build})=>{
  const mn=u(name),md=u(desc),b=build({cls,str,ref,dynamic}), attr=join(word(9),word(9),long(b.length),b,word(0),word(0));
  return join(word(access),word(mn),word(md),word(1),word(codeN),long(attr.length),attr);
 };
 const rows=methods.map(make),attr=join(word(boot.length),...boot);
 // Inert bytes for static parsing only. A JVM never loads the data.
 return new Uint8Array(join([0xca,0xfe,0xba,0xbe,0,0,0,52],word(cp.length+1),...cp,
   word(33),word(name),word(base),word(0),word(0),word(rows.length),...rows,word(1),word(bootN),long(attr.length),attr));
}
const rt='java/lang/Runtime',pb='java/lang/Process',file='Ljava/io/File;',st='Ljava/lang/String;',path='java/nio/file/Path';
const varray='([Ljava/lang/String;)V',runtime='([Ljava/lang/String;)Ljava/lang/Process;';
const lit=(s,i,str)=>[0x59,3+i,0x12,str(s),0x53];
const recipe='cmd /c dir \x01 /r',prefix=recipe.split('\x01')[0],view=recipe.replace('\x01','…'),empty=view.replace('…','');
function dirFixture({consume=false,collision=false,mismatched=false}={}){
 return fixture([{name:'read',desc:'(L'+path+';)V',access:9,build:({cls,str,ref,dynamic})=>{
  const ctor=(o,d)=>op(0xb7,ref(o,'<init>',d)),br='java/io/BufferedReader',ir='java/io/InputStreamReader';
  if(collision)str(prefix+'independent-fixture');
  return join([0x2a],op(0xb9,ref(path,'toString','()'+st,11)),[1,0,0x4c],
   [0x2b],op(0xba,dynamic(recipe,mismatched?'(Ljava/lang/Object;)'+st:'('+st+')'+st)),[0,0,0x3a,4],consume?[0x19,4,0x57]:[],
   op(0xb8,ref(rt,'getRuntime','()Ljava/lang/Runtime;')),[8],op(0xbd,cls('java/lang/String')),
   ...[shell,'/c','dir'].map((s,i)=>lit(s,i,str)),[0x59,6,0x2b,0x53],lit('/r',4,str),
   op(0xb6,ref(rt,'exec',runtime)),[0x4d],op(0xbb,cls(br)),[0x59],op(0xbb,cls(ir)),[0x59,0x2c],
   op(0xb6,ref(pb,'getInputStream','()Ljava/io/InputStream;')),
   ctor(ir,'(Ljava/io/InputStream;)V'),ctor(br,'(Ljava/io/Reader;)V'),
   [0x4e,0x2d],op(0xb6,ref(br,'readLine','()'+st)),[0x57,0xb1]);
 }}]);
}

function finding(value,{recovered=false,...fixtureOpts}={}){
 const b=dirFixture(fixtureOpts),name='fixture/ShellCapability.class';
 const e={name,bytes:b,ftype:'class',parsedBytecode:true,built:[view,empty],recovered:recovered?[value]:[]};
 const h={src:name,fullLine:value,match:'cmd /c '};
 return rule.hitTier(h,{entries:[e],byName:new Map([[name,e]])});
}
test('only derived views of one proved unused ADS recipe retain Review',()=>{
 for(const text of [prefix,view,empty])assert.equal(finding(text),'amber');
 assert.equal(finding(prefix,{consume:true}),'red');
 assert.equal(finding(prefix,{collision:true}),'red');
 assert.equal(finding(prefix,{mismatched:true}),'red');
 assert.equal(finding(view,{recovered:true}),'red');
 assert.equal(finding(prefix+'unknown'),'red');
});
