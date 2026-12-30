const test=require('node:test');
const assert=require('node:assert/strict');
const {localClassBytesProof, analyze}=require('./scanner-harness.cjs')();

// Inert class metadata only; no JVM or target mod executes during these tests.
function pool(){
 const a=[null],add=e=>(a.push(e),a.length-1),utf=s=>add({t:1,s}),cl=s=>add({t:7,i0:utf(s)}),
  lit=s=>add({t:8,i0:utf(s)}),ref=(o,k,d,t=10)=>add({t,i0:cl(o),i1:add({t:12,i0:utf(k),i1:utf(d)})});
 return {a,add,utf,cl,lit,ref};
}
const code=rows=>rows.map(([name,...args],pc)=>({name,pc,args}));
function classWriterCase(mode){
 const {a,add,utf,cl,lit,ref}=pool(),me='fixture/Generator',w='org/objectweb/asm/ClassWriter',lk='java/lang/invoke/MethodHandles$Lookup';
 const f=ref(me,'build','()[B'),d=ref(lk,'defineClass','([B)Ljava/lang/Class;');
 const build=code([['new',cl(w)],['dup'],['iconst_0'],['invokespecial',ref(w,'<init>','(I)V')],['astore_0'],
  ['aload_0'],['invokevirtual',ref(w,'visitEnd','()V')],['aload_0'],['invokevirtual',ref(w,'toByteArray','()[B')],['areturn']]);
 const methods=[{access:10,desc:'()[B',name:'build',__ins:build},
  {access:8,desc:'()V',name:'use',__ins:code([['invokestatic',ref('java/lang/invoke/MethodHandles','lookup','()Ljava/lang/invoke/MethodHandles$Lookup;')],
   ['invokestatic',f],['invokevirtual',d],['pop'],['return']])}];
 if(mode==='unknown-return')methods[0].__ins=code([['getstatic',ref(me,'unknown','[B',9)],['areturn']]);
 if(mode==='unknown-additional')methods.push({desc:'()V',__ins:code([['invokevirtual',ref('java/lang/invoke/MethodHandle','invokeExact','([B)Ljava/lang/Object;')],['return']])});
 if(mode==='indirect')add({t:15,kind:5,i0:d});
 return {pool:a,thisClass:me,methods};
}
test('class-definition operand can be proved across a statically bound local factory',()=>{
 assert.equal(localClassBytesProof(classWriterCase('known')),true);
 assert.equal(localClassBytesProof(classWriterCase('unknown-return')),false);
});
test('one benign generated class cannot cover a separate loader handle or unknown call',()=>{
 assert.equal(localClassBytesProof(classWriterCase('unknown-additional')),false);
 assert.equal(localClassBytesProof(classWriterCase('indirect')),false);
});
const URL_='https://fixture.invalid/example.dll';
const u2=n=>[n>>8,n&255],u4=n=>[n>>>24,n>>>16&255,n>>>8&255,n&255];
function classBytes(mode){
 const cp=pool(),{a,utf,cl,ref,lit}=cp,me='fixture/Display',thisClass=cl(me),sup=cl('java/lang/Object'),str=lit(URL_),Code=utf('Code'),cv=utf('ConstantValue');
 const fld=ref('java/lang/System','out','Ljava/io/PrintStream;',9),print=ref('java/io/PrintStream','println','(Ljava/lang/String;)V');
 const self=ref(me,'render','(Ljava/lang/String;)V'),defer=ref('fixture/Other','process','(Ljava/lang/String;)V');
 const op=(n,v)=>[n,...u2(v)];
 const caller=mode==='virtual'?[0x2a,0x12,str,...op(0xb6,self),0xb1]:[0x12,str,...op(0xb8,self),...(mode==='mixed'?[0x12,str,...op(0xb8,defer)]:[]),0xb1];
 const body=[...op(0xb2,fld),mode==='virtual'?0x2b:0x2a,...op(0xb6,print),0xb1];
 const attr=(name,data)=>[...u2(name),...u4(data.length),...data];
 function method(acc,k,d,code){return [...u2(acc),...u2(utf(k)),...u2(utf(d)),0,1,...attr(Code,[0,2,0,2,...u4(code.length),...code,0,0,0,0])];}
 const methods=[...method(mode==='virtual'?1:9,'main','()V',caller),...method(mode==='virtual'?1:10,'render','(Ljava/lang/String;)V',body)];
 const fields=[0,25,...u2(utf('META')),...u2(utf('Ljava/lang/String;')),0,1,...attr(cv,u2(mode==='same-field'?str:lit('unrelated')))];
 const data=a.slice(1).flatMap(e=>e.t===1?[1,...u2(Buffer.byteLength(e.s)),...Buffer.from(e.s)]:[7,8].includes(e.t)?[e.t,...u2(e.i0)]:[e.t,...u2(e.i0),...u2(e.i1)]);
 return Buffer.from([0xca,0xfe,0xba,0xbe,0,0,0,52,...u2(a.length),...data,0,33,...u2(thisClass),...u2(sup),0,0,0,1,...fields,0,2,...methods,0,0]);
}
function jar(items) {
  const locals = [], central = [];
  let offset = 0;
  for (const [filename, data] of items) {
    const name = Buffer.from(filename), l = Buffer.alloc(30), c = Buffer.alloc(46);
    l.writeUInt32LE(0x04034b50); c.writeUInt32LE(0x02014b50);
    for (const n of [18,22]) l.writeUInt32LE(data.length,n);
    for (const n of [20,24]) c.writeUInt32LE(data.length,n);
    l.writeUInt16LE(name.length,26); c.writeUInt16LE(name.length,28);
    c.writeUInt32LE(offset,42); offset += l.length+name.length+data.length;
    locals.push(l,name,data); central.push(c,name);
  }
  const end = Buffer.alloc(22); end.writeUInt32LE(0x06054b50);
  end.writeUInt16LE(items.length,8); end.writeUInt16LE(items.length,10);
  end.writeUInt32LE(central.reduce((s,b)=>s+b.length,0),12); end.writeUInt32LE(offset,16);
  return Buffer.concat([...locals,...central,end]);
}

async function tier(mode){
 const r=await analyze(new File([jar([['fixture/Display.class',classBytes(mode)]])],'fixture.jar'),()=>{});
 return r.findings.find(f=>f.rule.id==='h-sus-url')?.rule.tier;
}
test('fixed display wrapper is review-only; unrelated ConstantValue does not poison proof',async()=>assert.equal(await tier('valid'),'amber'));
test('unresolved mixed use of a link remains Review even with a provable print elsewhere',async()=>assert.equal(await tier('mixed'),'amber'));
test('overridable target and the same URL exported as a constant are unresolved',async()=>{
 assert.equal(await tier('virtual'),'amber');assert.equal(await tier('same-field'),'amber');
});
test('the display limit for review links never hides a later high-risk link',async()=>{
 const urls=Array.from({length:45},(_,i)=>'https://example.invalid/fixture-'+i+'.jar').concat('https://fixture.invalid/other.onion').join('\n');
 const r=await analyze(new File([jar([['src/Fixture.java',Buffer.from(urls)]])],'fixture.jar'),()=>{});
 const f=r.findings.find(x=>x.rule.id==='h-sus-url');
 assert.equal(f?.rule.tier,'red');assert.ok(f.hits.some(h=>h.v.includes('other.onion')));assert.ok(f.hits.length<=40);
});
test('settings-only Review cannot hide the same operational destination in code',async()=>{
 const addr='https://discord.com/api/webhooks/735123456789012345/fixture_test_endpoint_not_real';
 const r=await analyze(new File([jar([['config.yml',Buffer.from('notify: '+addr)],['src/Ref.java',Buffer.from('class Ref {String destination="'+addr+'";}')]])],'fixture.jar'),()=>{});
 assert.equal(r.findings.find(f=>f.rule.id==='h-sus-url')?.rule.tier,'red');
});
