const test=require('node:test'),a=require('node:assert/strict');
const rule=require('./scanner-harness.cjs')().RULES.find(x=>x.id==='dll-reflective');
const check=(name,source,word,ftype='native-src')=>rule.hitTier({src:name,match:word},{byName:new Map([[name,{name,source,text:source,ftype}]])});
test('native export or exact unresolved runtime symbol stays Review independently of a corroborated call',()=>{
 a.equal(check('test.def','LIBRARY test\nEXPORTS\n Alias=ReflectiveLoader @2 PRIVATE','ReflectiveLoader'),'amber');
 a.equal(check('test.c','static const char* symbol = "NtUnmapViewOfSection";','NtUnmapViewOfSection'),'amber');
 a.equal(check('test.c','extern int LdrLoadDll(void);','LdrLoadDll'),'red');
 a.equal(check('test.def','; EXPORTS ReflectiveLoader\nDESCRIPTION "ReflectiveLoader"','ReflectiveLoader'),null);
 a.equal(check('test.c','// "NtUnmapViewOfSection"\nconst int n=0;','NtUnmapViewOfSection'),null);
 a.equal(check('test.java','class MemoryModule {}','MemoryModule','java'),null);
});
