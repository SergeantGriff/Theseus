const test=require('node:test'), assert=require('node:assert/strict');
const {payloadByteProof}=require('./scanner-harness.cjs')();
const source='https://fixture.invalid/inert-example.dll';
const fixture='example/Flow', lookup='java/lang/invoke/MethodHandles$Lookup';
function meta(self){
 const pool=[null],add=v=>(pool.push(v),pool.length-1),utf=s=>add({t:1,s}),cl=s=>add({t:7,i0:utf(s)}),
  lit=s=>add({t:8,i0:utf(s)}), ref=(o,n,d)=>add({t:10,i0:cl(o),i1:add({t:12,i0:utf(n),i1:utf(d)})});
 const cls={thisClass:self,methods:[],pool};
 const method=(name,desc,build,access=8,exceptions=[])=>cls.methods.push({name,desc,access,exceptions,
  __ins:build(ref,lit,cl).map(([name,...args],pc)=>({name,pc,args}))});
 return {cls,method};
}
const stage=(r,l,c)=>[['new',c('java/net/URL')],['dup'],['ldc',l(source)],
 ['invokespecial',r('java/net/URL','<init>','(Ljava/lang/String;)V')],
 ['invokevirtual',r('java/net/URL','openStream','()Ljava/io/InputStream;')],
 ['invokevirtual',r('java/io/InputStream','readAllBytes','()[B')],['astore_2']];
const load=(ref)=>[['invokestatic',ref('java/lang/invoke/MethodHandles','lookup','()Ljava/lang/invoke/MethodHandles$Lookup;')],
 ['aload_2'],['invokevirtual',ref(lookup,'defineClass','([B)Ljava/lang/Class;')],['pop'],['return']];
const hits=(cls,resolve=()=>null)=>{const out=[];payloadByteProof(cls,resolve,x=>out.push(x));return out;};
test('typed remote bytes reaching the exact definition operand stay flagged',()=>{
 const f=meta(fixture);
 f.method('scan','()V',(r,l,c)=>[...stage(r,l,c),...load(r)]);
 assert.deepEqual(hits(f.cls),[source]);
});
test('network read and an unrelated byte array in the same method do not establish the chain',()=>{
 const f=meta(fixture);
 f.method('scan','([B)V',(r,l,c)=>[...stage(r,l,c),['aload_0'],['astore_2'],...load(r)]);
 assert.deepEqual(hits(f.cls),[]);
});
test('an unrelated class network read never raises a generic caller-byte bridge',()=>{
 const net=meta(fixture), loader=meta('example/Bridge');
 net.method('scan','()V',(r,l,c)=>[...stage(r,l,c),['return']]);
 loader.method('define','([B)V',r=>[['aload_0'],['astore_2'],...load(r)]);
 assert.deepEqual(hits(loader.cls),[]);
 assert.deepEqual(hits(net.cls),[]);
});
test('a uniquely resolved secondary static method cannot hide a linked payload',()=>{
 const net=meta(fixture), loader=meta('example/Bridge');
 net.method('scan','()V',(r,l,c)=>[...stage(r,l,c),['aload_2'],['invokestatic',r('example/Bridge','load','([B)V')],['return']]);
 loader.method('load','([B)V',r=>[['aload_0'],['astore_2'],...load(r)]);
 assert.deepEqual(hits(net.cls,n=>n==='example/Bridge'?loader.cls:null),[source]);
 assert.deepEqual(hits(net.cls),[]);
});
test('a uniquely resolved source helper preserves the exact returned byte origin',()=>{
 const f=meta(fixture);
 f.method('source','()[B',(r,l,c)=>[...stage(r,l,c),['aload_2'],['areturn']]);
 f.method('sink','()V',r=>[['invokestatic',r(fixture,'source','()[B')],['astore_2'],...load(r)]);
 assert.deepEqual(hits(f.cls),[source]);
});
test('compressed or encoded values are not cleared if directly tied to class definition',()=>{
 const f=meta(fixture);
 f.method('scan','()V',(r,l)=>[['invokestatic',r('java/util/Base64','getDecoder','()Ljava/util/Base64$Decoder;')],
   ['ldc',l('inert-metadata-not-a-class')], ['invokevirtual',r('java/util/Base64$Decoder','decode','(Ljava/lang/String;)[B')],
   ['astore_2'],...load(r)]);
 assert.deepEqual(hits(f.cls),[undefined]);
});
test('a literal URL in a fresh loader is not proof until that loader reaches class loading',()=>{
 const f=meta(fixture);
 const prep=(r,l,c)=>[['new',c('java/net/URLClassLoader')],['dup'],['iconst_1'],['anewarray',c('java/net/URL')],['dup'],['iconst_0'],
   ['new',c('java/net/URL')],['dup'],['ldc',l(source)],['invokespecial',r('java/net/URL','<init>','(Ljava/lang/String;)V')],['aastore'],
   ['invokespecial',r('java/net/URLClassLoader','<init>','([Ljava/net/URL;)V')]];
 f.method('install','()V',(r,l,c)=>[...prep(r,l,c),['pop'],['return']]);
 assert.deepEqual(hits(f.cls),[]);
 f.method('scan','()V',(r,l,c)=>[...prep(r,l,c),['ldc',l('example.Label')],['invokevirtual',r('java/lang/ClassLoader','loadClass','(Ljava/lang/String;)Ljava/lang/Class;')],['pop'],['return']]);
 assert.deepEqual(hits(f.cls),[source]);
});
