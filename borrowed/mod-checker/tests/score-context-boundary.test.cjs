const {test}=require('node:test'),a=require('node:assert/strict');
const {score}=require('./scanner-harness.cjs')();
const f=(id,tier,props={})=>({rule:{id,tier,cat:['find'],...props},hits:[{s:id+'.class',v:'inert control metadata'}]});
test('Review/inactive or informational family metadata cannot assert a known malware family',()=>{
 for(const [tier,props] of [['amber',{inert:true}],['orange',{}],['info',{}]]){
  const x=score([f('fam-strrat',tier,{family:'strrat',...props})],[],false);
  a.notEqual(x.level,'red');a.equal(x.family,null);
 }
 for(const family of ['fractureiser','silentnet','stargazers','weedhack','strrat','adwind']){
  const x=score([f('fam-control','red',{family})],[],false);
  a.equal(x.level,'red');a.equal(x.family,family);
 }
});
test('an inactive credential, hook or fetch cannot independently create a family',()=>{
 const logs=f('script-authorized-report','orange',{exfil:true}),post=f('h-http-post','amber');
 const context=f('cred-browser','amber',{inert:true});
 const oldHook=f('hook-example','amber',{cat:['hook','find'],inert:true});
 const oldStage=f('exec-jar-download','orange',{inert:true,fetches:true});
 const unrelated=[logs,post,context,oldHook,oldStage,f('exec-remote-load','amber'),f('exec-reflect-invoke','amber')];
 const a0=score(unrelated,[],false);
 a.equal(a0.family,null);a.notEqual(a0.level,'red');
 a.notEqual(score([logs,context,post],[],false).level,'red');
 const x=score([f('cred-mc-session','red'),f('hook-discord','red',{cat:['hook','find']})],[],false);
 a.equal(x.family,'infostealer');a.equal(x.level,'red');
 const y=score([f('exec-jar-download','orange'),f('h-actual-stage','red',{fetches:true,drops:true})],[],false);
 a.equal(y.family,'dropper');a.equal(y.level,'red');
});
test('inactive obfuscation remains visible but cannot upgrade a separate Review case to Malware',()=>{
 const review=[f('script-authorized-report','orange',{exfil:true})], marker=f('h-packed','amber',{inert:true,cat:['find','obf']});
 const x=score([...review,marker],[marker],false);
 a.equal(x.obfuscated,true);a.notEqual(x.level,'red');
 const known=f('pe-inject','red',{inject:true});
 a.equal(score([known,marker],[marker],false).level,'red');
 a.equal(score([marker],[marker],true).level,'red');
});
test('known positive stage behavior stays flagged for the seed case families',()=>{
 const pos=[
  [f('exec-powershell','red'),f('exec-native','amber'),f('exec-reflect-invoke','amber')],
  [f('fileless-mem','red'),f('info-network','info'),f('exec-remote-load','orange')],
  [f('cred-mc-session','red'),f('h-http-post','amber')],
  [f('h-sus-url','red'),f('fileless-mem','amber',{inert:true}),f('hwid','amber')],
 ];
 for(const rules of pos)a.equal(score(rules,[],false).level,'red',rules[0].rule.id);
});
