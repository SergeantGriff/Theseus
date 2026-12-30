const {test}=require('node:test'),assert=require('node:assert/strict');
const rule=require('./scanner-harness.cjs')().RULES.find(f=>f.id==='exec-powershell');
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
const rt='java/lang/Runtime',pb='java/lang/Process',file='Ljava/io/File;',st='Ljava/lang/String;',path='java/nio/file/Path';
const varray='([Ljava/lang/String;)V',runtime='([Ljava/lang/String;)Ljava/lang/Process;';
const lit=(s,i,str)=>[0x59,3+i,0x12,str(s),0x53];
function dirFixture(mode='dir',stdout=true){
 return fixture([{name:'read',desc:'(L'+path+';)V',access:9,build:({cls,str,ref})=>{
  const ctor=(o,d)=>op(0xb7,ref(o,'<init>',d)),br='java/io/BufferedReader',ir='java/io/InputStreamReader';
  return join([0x2a],op(0xb9,ref(path,'toString','()'+st,11)),[1,0,0x4c],
   op(0xb8,ref(rt,'getRuntime','()Ljava/lang/Runtime;')),[8],op(0xbd,cls('java/lang/String')),
   ...[shell,'/c',mode].map((s,i)=>lit(s,i,str)),[0x59,6,0x2b,0x53],lit('/r',4,str),
   op(0xb6,ref(rt,'exec',runtime)),[0x4d],op(0xbb,cls(br)),[0x59],op(0xbb,cls(ir)),[0x59,0x2c],
   op(0xb6,ref(pb,stdout?'getInputStream':'unknown','()Ljava/io/InputStream;')),
   ctor(ir,'(Ljava/io/InputStream;)V'),ctor(br,'(Ljava/io/Reader;)V'),
   [0x4e,0x2d],op(0xb6,ref(br,'readLine','()'+st)),[0x57,0xb1]);
 }}]);
}
function registry({importMode='import'}={}){
 const fn=(name,desc,access,build)=>({name,desc,access,build});
 const stage={t:'()'+file};
 const command=(write=false)=>fn(write?'importJob':'exportJob','('+(write?'':st)+file+')V',2,({cls,str,ref})=>
   join([0x2a],write?[8]:[0x10,6],op(0xbd,cls('java/lang/String')),
     ...[shell,'/c','reg',write?importMode:'export'].map((s,i)=>lit(s,i,str)),
     write?[]:[0x59,7,0x2b,0x53],write?[0x59,7,0x2b]:[0x59,8,0x2c],
     op(0xb6,ref('java/io/File','getAbsolutePath','()'+st)),[0x53],
     op(0xb6,ref(owner,'launch',varray)),[0xb1]));
 return fixture([
   command(),command(true),
   fn('launch',varray,0,({ref})=>join(op(0xb8,ref(rt,'getRuntime','()Ljava/lang/Runtime;')),[0x2b],op(0xb6,ref(rt,'exec',runtime)),[0x57,0xb1])),
   fn('newTemporary',stage.t,2,({str,ref})=>join([0x12,str('sample'),0x12,str('.reg')],
     op(0xb8,ref('java/io/File','createTempFile','('+st+st+')'+file)),[0x4c,0x2b],
     op(0xb6,ref('java/io/File','deleteOnExit','()V')),[0x2b,0xb0])),
   fn('store','('+file+')V',1,({cls,ref})=>join(op(0xbb,cls('java/io/FileOutputStream')),[0x59,0x2b],
     op(0xb7,ref('java/io/FileOutputStream','<init>','('+file+')V')),[0x4d,0x2a,0x2c],
     op(0xb6,ref(owner,'sink','(Ljava/io/OutputStream;)V')),[0x2c],op(0xb6,ref('java/io/OutputStream','close','()V')),[0xb1])),
   fn('load','('+file+')V',1,({ref})=>join([0x2a,0x2b],op(0xb6,ref('java/io/File','toURI','()Ljava/net/URI;')),
     op(0xb6,ref('java/net/URI','toURL','()Ljava/net/URL;')),op(0xb6,ref(owner,'load','(Ljava/net/URL;)V')),[0xb1])),
   fn('write','()V',1,({ref})=>join([0x2a],op(0xb7,ref(owner,'newTemporary',stage.t)),[0x4c,0x2a,0x2b],
     op(0xb6,ref(owner,'store','('+file+')V')),[0x2a,0x2b],
     op(0xb7,ref(owner,'importJob','('+file+')V')),[0xb1])),
   fn('read','('+st+')V',1,({ref})=>join([0x2a],op(0xb7,ref(owner,'newTemporary',stage.t)),[0x4d,0x2a,0x2b,0x2c],
     op(0xb7,ref(owner,'exportJob','('+st+file+')V')),[0x2a,0x2c],
     op(0xb6,ref(owner,'load','('+file+')V')),[0xb1])),
 ]);
}
function evaluate(bytes,extras=[]){
 const name='fixture-lib.jar ▸ fixture/ShellCapability.class';
 const e={name,bytes,ftype:'class',parsedBytecode:true},hit={src:name,fullLine:shell,match:'cmd\n/c\n'};
 const tier=rule.hitTier(hit,{entries:[e,...extras],byName:new Map([[name,e]])});
 return {tier,note:hit.reviewDetail};
}
test('alternate stream enumeration stays Review only for the real directory read linked to stdout',()=>{
 assert.equal(evaluate(dirFixture()).tier,'amber');
 assert.match(evaluate(dirFixture()).note,/path and redirection are unverified/);
 assert.equal(evaluate(dirFixture('unknown')).tier,'red');
 assert.equal(evaluate(dirFixture('dir',false)).tier,'red');
});
test('local registry import capability stays Review but directly referenced or incomplete class graphs do not qualify',()=>{
 assert.equal(evaluate(registry()).tier,'amber');
 assert.match(evaluate(registry()).note,/can modify Windows settings/);
 assert.equal(evaluate(registry({importMode:'unknown'})).tier,'red');
 assert.equal(evaluate(registry(),[{name:'entry.class',ftype:'class',text:owner.replaceAll('/','.'),parsedBytecode:true}]).tier,'red');
 assert.equal(evaluate(registry(),[{name:'entry.class',ftype:'class',parsedBytecode:false}]).tier,'red');
 assert.equal(evaluate(registry(),[{name:'config.json',ftype:'text',text:'{"entrypoints":["fixture.ShellCapability"]}'}]).tier,'red');
});

test('the verified registry wrappers are the only accepted callers of the generic dispatcher',()=>{
 const dependency=(name,referencedOwner,text)=>({
   name:'fixture-lib.jar ▸ '+name+'.class',ftype:'class',parsedBytecode:true,text,
   invokes:[{owner:referencedOwner,name:'launch',desc:varray,kind:'method'}],
 });
 assert.equal(evaluate(registry(),[dependency('fixture/Entry',owner)]).tier,'red');
 assert.equal(evaluate(registry(),[dependency('fixture/Related','fixture/Related',owner)]).tier,'red');
 assert.equal(evaluate(registry(),[dependency('fixture/Independent','fixture/Independent')]).tier,'amber');
});
