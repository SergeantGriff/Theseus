'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict');
const {verifiedWindowsDllSearchWrapper}=require('./scanner-harness.cjs')();
const api='AddDllDirectory', owner='fixture/WinApi', nested='fixture/AddressHolder', field='STOCK_PROVIDER';
const j='org/lwjgl/system/', mem=j+'MemoryStack', shared='L'+j+'SharedLibrary;',str='Ljava/lang/String;';
function pool(){
 const p=[null],add=x=>(p.push(x),p.length-1),u=s=>add({t:1,s}),type=s=>add({t:7,i0:u(s)}),
  literal=s=>add({t:8,i0:u(s)}),ref=(o,n,d,t=10)=>add({t,i0:type(o),i1:add({t:12,i0:u(n),i1:u(d)})});
 return {p,u,type,literal,ref};
}
const code=rows=>rows.map(([name,...args],pc)=>({name,pc,args}));
function fixture(mode='verified'){
 const w=pool(),b=pool();
 const wrapper={thisClass:owner,pool:w.p,fields:[{name:field,desc:shared,access:26}],methods:[
  {name:'<clinit>',desc:'()V',__ins:code([['ldc',w.type(owner)],['ldc',w.literal('org.lwjgl')],
   ['ldc',w.literal(mode==='other-library'?'unresolved':'kernel32')],['invokestatic',w.ref(j+'Library','loadNative','(Ljava/lang/Class;'+str+str+')'+shared)],
   ['putstatic',w.ref(owner,field,shared,9)],['return']])},
  {name:api,desc:'('+str+')J',access:9,__ins:code([
   ['getstatic',w.ref(nested,api,'J',9)],['lstore_1'],
   ['invokestatic',w.ref(mem,'stackPush','()L'+mem+';')],['astore_3'],
   ['aload_3'],[mode==='different-path'?'aload_2':'aload_0'],['iconst_1'],['invokevirtual',w.ref(mem,'nUTF16Safe','(Ljava/lang/CharSequence;Z)I')],['pop'],
   ['aload_0'],['ifnonnull',3],['lconst_0'],['goto',3],['aload_3'],['invokevirtual',w.ref(mem,'getPointerAddress','()J')],
   [mode==='different-pointer'?'lload_0':'lload_1'],['invokestatic',w.ref(j+'JNI','callPP','(JJ)J')],['lreturn']
  ])}
 ]};
 const holder={thisClass:nested,pool:b.p,fields:[{name:api,desc:'J',access:25}],methods:[{
    name:'<clinit>',desc:'()V',__ins:code([
     ['getstatic',b.ref(owner,field,shared,9)],
     ['ldc',b.literal(mode==='different-symbol'?'fixtureAlternate':api)],
     ['invokestatic',b.ref(j+'APIUtil','apiGetFunctionAddress','(L'+j+'FunctionProvider;'+str+')J')],
     ['putstatic',b.ref(nested,api,'J',9)],['return']
    ])
 }]};
 return [wrapper,holder];
}
test('verified binding requires the system library, exact function pointer and bound caller path',()=>{
 assert.equal(verifiedWindowsDllSearchWrapper(...fixture()),true);
 for(const mode of ['other-library','different-symbol','different-pointer','different-path'])
  assert.equal(verifiedWindowsDllSearchWrapper(...fixture(mode)),false,mode);
});
test('resolving a name without the matching JNI function or ambiguous ownership is not a proof',()=>{
 const [wrapper,holder]=fixture();
 assert.equal(verifiedWindowsDllSearchWrapper(wrapper,{...holder,thisClass:'fixture/Unrelated'}),false);
 assert.equal(verifiedWindowsDllSearchWrapper({...wrapper,methods:wrapper.methods.slice(0,1)},holder),false);
});
