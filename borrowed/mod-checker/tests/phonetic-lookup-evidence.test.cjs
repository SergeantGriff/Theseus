const {test}=require('node:test'),assert=require('node:assert/strict');
const {plainPhoneticTableStrings}=require('./scanner-harness.cjs')();
const latin=new TextDecoder('latin1'), cp=s=>latin.decode(Buffer.from(s));
function fixture(mode='plain'){
 const p=[null],add=x=>(p.push(x),p.length-1),u=s=>add({t:1,s}),cl=s=>add({t:7,i0:u(s)}),
  nameType=(n,d)=>add({t:12,i0:u(n),i1:u(d)}), ref=(o,n,d,t=10)=>add({t,i0:cl(o),i1:nameType(n,d)}),
  lit=s=>add({t:8,i0:u(cp(s))}),type=d=>add({t:16,i0:u(d)});
 const owner='fixture/Lookup',md='([Ljava/lang/String;)Ljava/lang/String;',functionDesc='()Ljava/util/function/Function;';
 const fn=ref('java/lang/invoke/LambdaMetafactory','metafactory',
  '(Ljava/lang/invoke/MethodHandles$Lookup;Ljava/lang/String;Ljava/lang/invoke/MethodType;Ljava/lang/invoke/MethodType;Ljava/lang/invoke/MethodHandle;Ljava/lang/invoke/MethodType;)Ljava/lang/invoke/CallSite;');
 const mref=add({t:15,i0:fn,kind:6}), bootstrap=Array.from({length:2},(_,z)=>({mref,args:[
  type('(Ljava/lang/Object;)Ljava/lang/Object;'),add({t:15,kind:6,i0:ref(owner,'index'+z,md)}),type(md)]}));
 const boot=(n)=>add({t:18,i0:n,i1:nameType('apply',functionDesc)});
 const code=rows=>rows.map(([name,...args],pc)=>({name,args,pc}));
 const z=n=>n<6?['iconst_'+n]:['bipush',n];
 const glyphs=[...('ㄅㄆㄇㄈㄉㄊㄋㄌㄍㄎㄏㄐ')],roman=[...('bpmfdtnlgkhj')];
 const ints=glyphs.map(lit);
 if(mode==='bad-row')ints[4]=lit('not a phonetic glyph');
 if(mode==='wrong-meaning')ints[4]=lit('ㄆ');
 const rows=[z(glyphs.length),['anewarray',cl('[Ljava/lang/String;')]];
 for(let i=0;i<glyphs.length;i++)rows.push(['dup'],z(i),z(2),['anewarray',cl('java/lang/String')],
  ['dup'],z(0),['ldc',lit(roman[i])],['aastore'],['dup'],z(1),['ldc',ints[i]],['aastore'],['aastore']);
 const stream='java/util/stream/Stream',map='Ljava/util/Map;';
 rows.push(['invokestatic',ref(stream,'of','([Ljava/lang/Object;)Ljava/util/stream/Stream;')],
    ['invokedynamic',boot(0)],['invokedynamic',boot(1)],
    ['invokestatic',ref('java/util/stream/Collectors','toMap','(Ljava/util/function/Function;Ljava/util/function/Function;)Ljava/util/stream/Collector;')],
    ['invokeinterface',ref(stream,'collect','(Ljava/util/stream/Collector;)Ljava/lang/Object;',11)],
    ['checkcast',cl('java/util/Map')],['putstatic',ref(owner,'VALUES',map,9)],['return']);
 const methods=[{name:'<clinit>',desc:'()V',access:8,__ins:code(rows)},...Array.from({length:2},(_,i)=>
   ({name:'index'+i,desc:md,access:10,__ins:code([['aload_0'],z(mode==='same-getter'?0:i),['aaload'],['areturn']])}))];
 if(mode==='independent')methods.push({name:'other',desc:'()V',access:8,__ins:code([['ldc',ints[1]],['pop'],['return']])});
 return {thisClass:owner,pool:p,bootstrap,methods,fields:[{name:'VALUES',desc:map,access:26}]};
}
test('strictly decoded typed phonetic lookup is data, not encrypted text',()=>{
 const x=plainPhoneticTableStrings(fixture());
 assert.equal(x.size,12);
 assert.ok(x.has(cp('ㄆ')));
 assert.equal(plainPhoneticTableStrings(fixture('bad-row')).size,0);
 assert.equal(plainPhoneticTableStrings(fixture('wrong-meaning')).size,0);
 assert.equal(plainPhoneticTableStrings(fixture('same-getter')).size,0);
});
test('a literal used in the lookup but also in an unproved method remains flagged',()=>{
 const x=plainPhoneticTableStrings(fixture('independent'));
 assert.equal(x.size,11);
 assert.equal(x.has(cp('ㄆ')),false);
});
