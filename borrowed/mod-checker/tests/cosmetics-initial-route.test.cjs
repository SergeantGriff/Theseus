const {test}=require('node:test'),assert=require('node:assert/strict');
// Expose the test-only helpers in the existing isolated DOM shim, without
// widening the production scanner or shared harness exports.
const fs=require('node:fs'),testLoader={exports:{}};
const probe=fs.readFileSync(require.resolve('./scanner-harness.cjs'),'utf8')
 .replace('({mcAccountSavePath,','({mcCosmeticRoute,mcCosmeticActionProof,mcAccountSavePath,');
new Function('require','module','__dirname',probe)(require,testLoader,__dirname);
const {mcCosmeticRoute,mcHeaderEvidence,mcSessionRule}=testLoader.exports();
const origin='https://jochzgtpyiakdeivfxeq.supabase.co', path='/functions/v1/equip-cosmetic', url=origin+path;
function fixture({address=url,method='POST',header='mc-ac-token',redirect=false,escape=false,bootstrap='java/lang/invoke/StringConcatFactory'}={}){
 const pool=[null],add=r=>(pool.push(r),pool.length-1),u=s=>add({t:1,s}),cl=s=>add({t:7,i0:u(s)}),nt=(n,d)=>add({t:12,i0:u(n),i1:u(d)});
 const ref=(o,n,d)=>add({t:10,i0:cl(o),i1:nt(n,d)}),lit=s=>add({t:8,i0:u(s)});
 const owner='java/net/HttpURLConnection',handle=add({t:15,kind:6,i0:ref(bootstrap,'makeConcatWithConstants','()V')});
 const bsm=[{mref:handle,args:[lit('Bearer \u0001')]}],concat=add({t:18,i0:0,i1:nt('makeConcatWithConstants','(Ljava/lang/String;)Ljava/lang/String;')});
 const xs=[['ldc',lit(address)],['invokestatic',ref('java/net/URI','create','(Ljava/lang/String;)Ljava/net/URI;')],
  ['invokevirtual',ref('java/net/URI','toURL','()Ljava/net/URL;')],
  ['invokevirtual',ref('java/net/URL','openConnection','()Ljava/net/URLConnection;')],['checkcast',cl(owner)],['astore_1'],
  ['aload_1'],['ldc',lit(method)],['invokevirtual',ref(owner,'setRequestMethod','(Ljava/lang/String;)V')],
  ['aload_1'],['ldc',lit(header)],['aload_0'],['invokedynamic',concat],['invokevirtual',ref(owner,'setRequestProperty','(Ljava/lang/String;Ljava/lang/String;)V')]];
 const at=xs.length-1;
 if(redirect)xs.push(['aload_1'],['iconst_1'],['invokevirtual',ref(owner,'setInstanceFollowRedirects','(Z)V')]);
 if(escape)xs.push(['aload_1'],['invokestatic',ref('fixture/Other','opaque','(Ljava/net/HttpURLConnection;)V')]);
 xs.push(['aload_1'],['invokevirtual',ref(owner,'getResponseCode','()I')],['pop'],['return']);
 const m={name:'fixture',desc:'(Ljava/lang/String;)V',access:8,__ins:xs.map(([name,...args],pc)=>({name,args,pc}))};
 return mcHeaderEvidence({pool,bootstrap:bsm,thisClass:'fixture/Cosmetics',methods:[m]},m,at);
}
test('only the two exact HTTPS cosmetic paths and no URL decorations are policy matches',()=>{
 assert.equal(mcCosmeticRoute(url),path);
 assert.equal(mcCosmeticRoute(origin+'/functions/v1/set-cosmetic-color'),'/functions/v1/set-cosmetic-color');
 for(const d of [url+'?redirect=https://other.invalid',url+'#x',url+'/',url.replace('.supabase.co','.supabase.co.other.invalid'),
  url.replace('https://','https://user@'),origin+'/functions/v1/report',url.replace('https:','http:'),origin+':443'+path]){
   assert.equal(mcCosmeticRoute(d),'',d);
   const r=fixture({address:d});assert.equal(r.sent,true);assert.ok(!r.cosmeticRoute,d);
 }
});
test('only a proved same-connection POST with the bearer credential header is eligible for action analysis',()=>{
 assert.equal(fixture().cosmeticRoute,path);
 for(const x of [{method:'GET'},{header:'Authorization'},{redirect:true},{escape:true},{bootstrap:'fixture/Unknown'}]){
  const r=fixture(x);assert.equal(r.sent,true);assert.ok(!r.cosmeticRoute,JSON.stringify(x));
 }
});
test('a route-shaped credential send without UI proof or mixed with an unrecognized sink remains red',()=>{
 const f={reads:1,other:[],outbound:new Set(),cosmeticRoutes:[{n:'example',d:'(Ljava/lang/String;)V',route:path}]};
 for(const extra of [{},{other:['unknown call']},{outbound:new Set(['distinct external sink'])}]){
  const e={name:'fixture.class',ftype:'class',invokes:[{owner:'net/minecraft/client/User',name:'getAccessToken'}],__tokf:{...f,...extra}};
  const result=mcSessionRule({entries:[e]});
  assert.ok(result&&(!result.forceTier||result.forceTier==='red'));
 }
});
