const {test}=require('node:test'),assert=require('node:assert/strict');
const {RULES}=require('./scanner-harness.cjs')();
const rule=RULES.find(r=>r.id==='exec-powershell');
function nativeEvidence({dll=true,forwarded=false,missing=false,executable=true}={}){
 const b=Buffer.alloc(0x620), p=0x80,o=p+24, sh=o+0xf0;
 b.write('MZ',0); b.writeUInt32LE(p,60); b.writeUInt32LE(0x4550,p);
 b.writeUInt16LE(0x8664,p+4); b.writeUInt16LE(1,p+6); b.writeUInt16LE(0xf0,p+20);
 b.writeUInt16LE(dll?0x2002:2,p+22); b.writeUInt16LE(0x20b,o);
 b.writeUInt32LE(16,o+108); b.writeUInt32LE(0x1000,o+112); b.writeUInt32LE(0xa0,o+116);
 b.write('.data',sh); b.writeUInt32LE(0x1000,sh+12); b.writeUInt32LE(0x400,sh+16); b.writeUInt32LE(0x200,sh+20);
 if(executable)b.writeUInt32LE(0x20000000,sh+36);
 const t=0x200, exports=['system','_wsystem','_popen','_wpopen'];
 b.writeUInt32LE(4,t+20); b.writeUInt32LE(missing?3:4,t+24);
 b.writeUInt32LE(0x1040,t+28); b.writeUInt32LE(0x1060,t+32); b.writeUInt32LE(0x1070,t+36);
 for(let i=0;i<exports.length;i++){
  b.writeUInt32LE(forwarded?0x1080:0x1200+i,0x240+4*i); b.writeUInt32LE(0x1100+0x10*i,0x260+4*i);
  b.writeUInt16LE(i,0x270+2*i); b.write(exports[i],0x300+0x10*i);
 }
 // There are no executable machine instructions in this synthetic metadata.
 return new Uint8Array(b);
}
function tier({bytes=nativeEvidence(),strs=['cmd.exe',' /c '],match='cmd.exe\n /c ',line='cmd.exe',native={format:'PE',role:'library'},...rest}={}){
 const e={name:'fixture.dll',native,bytes,ftype:'pe',strings:strs,...rest};
 return rule.hitTier({src:e.name,fullLine:line,match},{byName:new Map([[e.name,e]])});
}
test('separate native shell string records and resolved generic C exports remain a Review finding',()=>{
 assert.equal(tier(),'amber'); // no exemption based on file names or vendor
 assert.equal(tier({bytes:nativeEvidence({forwarded:true})}),'red');
 assert.equal(tier({bytes:nativeEvidence({missing:true})}),'red');
 assert.equal(tier({bytes:nativeEvidence({executable:false})}),'red');
 assert.equal(tier({bytes:nativeEvidence({dll:false})}),'red');
});
test('complete or unproved native command records keep original severity',()=>{
 assert.equal(tier({strs:['cmd.exe',' /c fixture-unresolved']}),'red');
 assert.equal(tier({match:'cmd.exe /c ',line:'cmd.exe /c fixture-unresolved'}),'red');
 assert.equal(tier({truncated:true}),'red');
 assert.equal(tier({polyglot:true}),'red');
 assert.equal(tier({native:{format:'PE',role:'library',packed:true}}),'red');
});
