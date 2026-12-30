const test=require('node:test');
const assert=require('node:assert/strict');
const {reflectionSymbolHit,javaRemoteLoadTier,jvmDiagnosticOnly,jvmUrlMetadataCopy}=require('./scanner-harness.cjs')();
const ctx=(e)=>({entries:[e],byName:new Map([[e.name,e]])});
const hit=(e,match,fullLine=match)=>({src:e.name,match,fullLine,line:fullLine});
const record=(invokes,data=[])=>({name:'fixture/Test.class',ftype:'class',parsedBytecode:true,invokes,dataSet:new Set(data)});
test('getting the runtime singleton is not reflection; separate real reflection remains visible',()=>{
 const owner='java/lang/Runtime',runtime={owner,name:'getRuntime',desc:'()Ljava/lang/Runtime;',kind:'method'};
 const r=record([runtime]);
 assert.equal(reflectionSymbolHit(hit(r,'getRuntime'),ctx(r)),false);
 assert.equal(reflectionSymbolHit(hit(r,'getRuntime','java.lang.Runtime.getRuntime java.lang.Runtime/getRuntime'),ctx(r)),false);
 assert.equal(reflectionSymbolHit(hit(r,'getDeclaredMethod'),ctx(r)),true);
 const unknown=record([runtime],['getRuntime']);
 assert.equal(reflectionSymbolHit(hit(unknown,'getRuntime'),ctx(unknown)),true);
});
test('verified JarInputStream references do not by themselves establish class loading',()=>{
 const r=record([{owner:'java/util/jar/JarInputStream',name:'getNextJarEntry',desc:'()Ljava/util/jar/JarEntry;',kind:'method'}]);
 assert.equal(javaRemoteLoadTier(hit(r,'JarInputStream','java/util/jar/JarInputStream'),ctx(r)),null);
 assert.equal(javaRemoteLoadTier(hit(r,'JarInputStream','Ljava/util/jar/JarInputStream;'),ctx(r)),null);
 assert.equal(javaRemoteLoadTier(hit(r,'defineClass'),ctx(r)),'amber');
 const mixed=ctx(r);mixed.__payloadProof={entryCount:1,entries:new Map([[r.name,'actual linked control']]),urls:new Set()};
 assert.equal(javaRemoteLoadTier(hit(r,'JarInputStream','java/util/jar/JarInputStream'),mixed),'red');
 const literal=record(r.invokes,['JarInputStream']);
 assert.equal(javaRemoteLoadTier(hit(literal,'JarInputStream','java/util/jar/JarInputStream'),ctx(literal)),'amber');
 assert.equal(javaRemoteLoadTier(hit({...r,truncated:true},'JarInputStream','java/util/jar/JarInputStream'),ctx({...r,truncated:true})),'amber');
});
const u2=x=>[x>>>8&255,x&255],u4=x=>[x>>>24,x>>>16&255,x>>>8&255,x&255];
const op=(n,i)=>[n,...u2(i)];
function cls(build){
 const cp=[null],add=e=>(cp.push(e),cp.length-1),utf=s=>add({t:1,s}),c=s=>add({t:7,i0:utf(s)}),l=s=>add({t:8,i0:utf(s)}),
  r=(o,m,d,t=10)=>add({t,i0:c(o),i1:add({t:12,i0:utf(m),i1:utf(d)})});
 const self='fixture/Test',ci=c(self),sp=c('java/lang/Object'),co=utf('Code');
 const methods=build({utf,c,l,r,self}).map(([access,n,d,body])=>{
  const code=[0,4,0,4,...u4(body.length),...body,0,0,0,0];
  return [...u2(access),...u2(utf(n)),...u2(utf(d)),0,1,...u2(co),...u4(code.length),...code];
 });
 const pool=cp.slice(1).flatMap(e=>e.t===1?[1,...u2(Buffer.byteLength(e.s)),...Buffer.from(e.s)]:[7,8].includes(e.t)?[e.t,...u2(e.i0)]:[e.t,...u2(e.i0),...u2(e.i1)]);
 const bytes=Buffer.from([0xca,0xfe,0xba,0xbe,0,0,0,52,...u2(cp.length),...pool,0,33,...u2(ci),...u2(sp),0,0,0,0,...u2(methods.length),...methods.flat(),0,0]);
 return {...record([]),bytes,size:bytes.length,classInternalName:self};
}
test('an exact literal used only in a standard terminal exception is diagnostic, mixed data is not',()=>{
 let label='Unsafe diagnostic path';
 function f(mixed){
  return cls(({c,l,r})=>{
   const o='java/io/IOException',v=l(label);
   return [[8,'first','()V',[...op(0xbb,c(o)),0x59,0x12,v,...op(0xb7,r(o,'<init>','(Ljava/lang/String;)V')),0xbf]],
    ...(mixed?[[8,'second','()Ljava/lang/String;',[0x12,v,0xb0]]]:[])];
  });
 }
 const e=f(false);e.dataSet.add(label);
 assert.equal(jvmDiagnosticOnly(e,label),true);
 assert.equal(reflectionSymbolHit(hit(e,'Unsafe',label),ctx(e)),false);
 const unknown=f(true);unknown.dataSet.add(label);
 assert.equal(reflectionSymbolHit(hit(unknown,'Unsafe',label),ctx(unknown)),true);
});
test('a proven owner-specific URL metadata copy is distinct from a loader-shaped unknown body',()=>{
 function f(mixed){
  return cls(({c,r,self})=>{
   const d='(Ljava/lang/String;)V';
   return [
    [0,'<init>',d,[0x2a,...op(0xb7,r('java/lang/Object','<init>','()V')),0x2a,0x2b,...op(0xb5,r(self,'text','Ljava/lang/String;',9)),0xb1]],
    [0,'addURL','(Ljava/net/URL;)L'+self+';',[...op(0xbb,c(self)),0x59,0x2b,
     ...op(0xb6,r('java/net/URL',mixed?'getPath':'toExternalForm','()Ljava/lang/String;')),
     ...op(0xb7,r(self,'<init>',d)),0xb0]],
   ];
  });
 }
 const e=f(false),m=f(true);
 assert.equal(jvmUrlMetadataCopy(e,ctx(e)),true);
 assert.equal(javaRemoteLoadTier(hit(e,'addURL'),ctx(e)),null);
 assert.equal(javaRemoteLoadTier(hit(m,'addURL'),ctx(m)),'amber');
});
