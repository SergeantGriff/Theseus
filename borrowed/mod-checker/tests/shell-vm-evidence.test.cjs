const {test}=require('node:test'),assert=require('node:assert/strict');
const {RULES}=require('./scanner-harness.cjs')();
const word=x=>Buffer.from([x>>8,x&255]),long=x=>Buffer.from([0,0,x>>8,x&255]);
const join=(...x)=>Buffer.concat(x.map(a=>Buffer.isBuffer(a)?a:Buffer.from(a)));
// Non-executable scanner input. No JVM loads the bytes; all commands and
// unproved operations below are inert data in a fabricated constant pool.
function classBytes(make, descriptor='()V'){
  const cp=[],add=x=>(cp.push(x),cp.length),u=s=>add(join([1],word(Buffer.byteLength(s)),Buffer.from(s)));
  const cls=s=>add(join([7],word(u(s)))),str=s=>add(join([8],word(u(s))));
  const ref=(o,n,d,t=10)=>add(join([t],word(cls(o)),word(add(join([12],word(u(n)),word(u(d)))))));
  const name=cls('example/StaticFixture'),parent=cls('java/lang/Object'),method=u('inspect'),desc=u(descriptor),codeN=u('Code');
  const body=make({cls,str,ref}),attr=join(word(16),word(8),long(body.length),body,word(0),word(0));
  return new Uint8Array(join([0xca,0xfe,0xba,0xbe,0,0,0,52],word(cp.length+1),...cp,word(33),word(name),word(parent),
    word(0),word(0),word(1),word(9),word(method),word(desc),word(1),word(codeN),long(attr.length),attr,word(0)));
}
const op=(n,i)=>join([n],word(i));
const shell=RULES.find(x=>x.id==='exec-powershell'),dbg=RULES.find(x=>x.id==='sus-antivm');
function tier(rule,bytes,needle,fullLine,names=[]){
 const e={name:'fixture.class',ftype:'class',text:fullLine,bytes,parsedBytecode:true,invokes:names.map(name=>({name,owner:'example/Owner'}))};
 return rule.hitTier({src:e.name,match:needle,line:fullLine,fullLine},{byName:new Map([[e.name,e]])});
}
function argv({dynamic=false,use='direct',redirect=false}={}){
 return classBytes(({cls,str,ref})=>{
 const cmd=str('cmd'),arg=str('/c'),cmdJob=str('ver');
 const entries=join([6],op(0xbd,cls('java/lang/String')),[0x59,3,0x12,cmd,0x53,0x59,4,0x12,arg,0x53,0x59,5],dynamic?[0x2a]:[0x12,cmdJob],[0x53]);
 const i=ref('java/lang/Runtime','exec','([Ljava/lang/String;)Ljava/lang/Process;');
 return join(redirect?[0xa7,0,10]:[],op(0xb8,ref('java/lang/Runtime','getRuntime','()Ljava/lang/Runtime;')),entries,
   use==='direct'?op(0xb6,i):op(0xb8,ref('example/Deferred','inspect','([Ljava/lang/String;)V')),[0x57,0xb1]);});
}
test('unrelated class string records cannot manufacture confirmed hidden shell activity',()=>{
 const read=b=>tier(shell,b,'cmd\n/c\n','cmd');
 assert.equal(read(argv()),null);assert.equal(read(argv({use:'escape'})),'amber');
 assert.equal(read(argv({dynamic:true})),'red');assert.equal(read(argv({redirect:true})),'red');
 assert.equal(tier(shell,argv(),'cmd /c ','cmd /c unknown'),'red');
});
test('a debugger method name alone is not an observed live predicate, but remains Review',()=>{
 const b=classBytes(({str})=>join([0x12,str('isDebuggerConnected'),0x57,0xb1]));
 assert.equal(tier(dbg,b,'isDebuggerConnected','isDebuggerConnected'),'amber');
});
function guard(other=false){
 return classBytes(({ref})=>{
 const pred=ref('example/RuntimeView','isDebuggerConnected','()Z'),unit=ref('kotlin/Unit','INSTANCE','Lkotlin/Unit;',9);
 const context=ref('kotlin/coroutines/Continuation','getContext','()Lkotlin/coroutines/CoroutineContext;',11);
 const element=ref('kotlin/coroutines/CoroutineContext','get','(Lkotlin/coroutines/CoroutineContext$Key;)Lkotlin/coroutines/CoroutineContext$Element;',11);
 const callback=ref('kotlin/jvm/functions/Function1','invoke','(Ljava/lang/Object;)Ljava/lang/Object;',11);
 return join(op(0xb8,pred),[0x9a,0,7],op(0xb2,unit),[0xb0,0x2c],op(0xb9,context),[1,0,0x2a],op(0xb9,element),[2,0,0x59,0xc6,0,14,0x2b,0x5f],op(0xb9,callback),[2,0,0x57,0xa7,0,4,0x57],
   other?op(0xb8,ref('example/Unknown','action','()V')):[],op(0xb2,unit),[0xb0]);
 });}
test('presence-only coroutine instrumentation is Review, extra unproved work retains original tier',()=>{
 const check=b=>tier(dbg,b,'isDebuggerConnected','isDebuggerConnected',['isDebuggerConnected']);
 assert.equal(check(guard(false)),'amber');assert.equal(check(guard(true)),'red');
});
test('debugger-context Review requires the whole bounded coroutine callback path',()=>{
 const desc='(Lkotlin/coroutines/CoroutineContext$Key;Lkotlin/jvm/functions/Function1;Lkotlin/coroutines/Continuation;)Ljava/lang/Object;';
 const fixture=(kind)=>classBytes(({cls,ref})=>{
   const pred=ref('example/RuntimeView','isDebuggerConnected','()Z'),unit=ref('kotlin/Unit','INSTANCE','Lkotlin/Unit;',9);
   const context=ref('kotlin/coroutines/Continuation','getContext','()Lkotlin/coroutines/CoroutineContext;',11);
   const element=ref('kotlin/coroutines/CoroutineContext','get','(Lkotlin/coroutines/CoroutineContext$Key;)Lkotlin/coroutines/CoroutineContext$Element;',11);
   const callback=ref('kotlin/jvm/functions/Function1','invoke','(Ljava/lang/Object;)Ljava/lang/Object;',11);
   const sentinel=ref(kind==='opaque'?'example/Other':'kotlin/coroutines/intrinsics/IntrinsicsKt','getCOROUTINE_SUSPENDED','()Ljava/lang/Object;');
   const constructor=kind==='extra'?join(op(0xbb,cls('example/Mock')),[0x59],op(0xb7,ref('example/Mock','<init>','()V')),[0x57]):[];
   return join(op(0xb8,pred),[0x9a,0,7],op(0xb2,unit),[0xb0],constructor,[0x2c],op(0xb9,context),[1,0,0x2a],op(0xb9,element),[2,0,0x59,0xc6,0,kind==='wrongNullTarget'?18:17,kind==='wrongSlot'?0x2a:0x2b,0x5f],op(0xb9,callback),[2,0,0x57],op(0xb2,unit),[0xa7,0,5,0x57,0x01,0x59],op(0xb8,sentinel),[0xa6,0,kind==='branch'?5:4,0xb0,0x57],op(0xb2,unit),[0xb0]);
 },kind==='wrongSignature'?'()V':desc);
 const check=b=>tier(dbg,b,'isDebuggerConnected','isDebuggerConnected',['isDebuggerConnected']);
 assert.equal(check(fixture('standard')),'amber');
 for(const kind of ['opaque','branch','extra','wrongNullTarget','wrongSlot','wrongSignature'])
   assert.equal(check(fixture(kind)),'red',kind);
});
