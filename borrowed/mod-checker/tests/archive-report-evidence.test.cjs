const {test}=require('node:test');
const assert=require('node:assert/strict');
const {HEUR,score,stolenInventory,theftMechanics}=require('./scanner-harness.cjs')();
const rule=HEUR.find(h=>h.id==='infect-jars');
// Inert scanner-input records, not runnable Java or malware.
function archiveEvidence({own=false,kind='zip',replacement=false}={}) {
 const name='fixtures/ArchiveCollector.class';
 const invokes=[['java/util/jar/JarFile','<init>'],['java/nio/file/Files','list'],
   [kind==='jar'?'java/util/jar/JarOutputStream':'java/util/zip/ZipOutputStream','<init>']];
 if(replacement) invokes.push(['java/nio/file/Files','move']);
 return {name,ftype:'class',strings:['mods','.jar','META-INF/mods.toml',...(own?[name]:[])],invokes:invokes.map(([owner,name])=>({owner,name}))};
}
test('collecting metadata from mod jars into an ordinary ZIP is review, not infection',()=>{
 const x=rule.fn({entries:[archiveEvidence()]});
 assert.ok(x); assert.notEqual(x.forceTier,'red'); assert.notEqual(x.flags?.inject,true);
 const f={rule:{...rule,tier:x.forceTier,...x.flags},hits:x.hits};
 const contextual=['exfil-zip','exec-reflect-invoke','exec-native','h-hidden-code'].map(id=>({rule:{id,tier:'amber',cat:['find']},hits:[{s:'fixture.class'}]}));
 assert.notEqual(score([f,...contextual],[],false).level,'red');
 // An independently supported malicious verdict cannot be downgraded by an archive review.
 const independent={rule:{id:'cred-mc-session',tier:'red',cat:['find']},hits:[{s:'other.class'}]};
 assert.equal(score([f,...contextual,independent],[],false).level,'red');
});
test('self-copy evidence and direct archive-replacement indicators retain red',()=>{
 for(const row of [{own:true},{kind:'jar'},{replacement:true}]) {
   const x=rule.fn({entries:[archiveEvidence(row)]});
   assert.equal(x.forceTier,'red'); assert.equal(x.flags.inject,true);
 }
});
test('mod compatibility names and ordinary encryption do not allege account theft',()=>{
 const e={name:'fixtures/WorldShare.class',text:'Lunar\nFeather\nAES/GCM/NoPadding\n.vsh\n.fsh'};
 const result={ctx:{entries:[e],allText:e.text},findings:[]};
 assert.equal(stolenInventory(result).length,0);
 const m=theftMechanics(result);
 assert.ok(!m.steps.some(s=>s.what==='Decrypts the stolen values'));
 assert.equal(m.staging.length,0);
});
test('actual credential and decryption findings retain the report evidence',()=>{
 const e={name:'fixtures/Detected.class',text:'Lunar\nAES/GCM/NoPadding'};
 const result={ctx:{entries:[e],allText:e.text},findings:[
  {rule:{id:'cred-mc-clients',tier:'red'},hits:[{s:e.name}]},
  {rule:{id:'bc-aesgcm-steal',tier:'orange'},hits:[{s:e.name}]}]};
 assert.match(stolenInventory(result)[0].what,/Lunar/);
 assert.ok(theftMechanics(result).steps.some(s=>s.what==='Decrypts the stolen values'));
});
