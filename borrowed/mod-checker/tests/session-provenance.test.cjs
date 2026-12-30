const {test}=require('node:test'),assert=require('node:assert/strict');
const {mcHeaderEvidence,mcSessionRule}=require('./scanner-harness.cjs')();
// Abstract instruction records without executable bytecode, personal tokens or actual I/O.
function fixture({origin='https://api.minecraftservices.com',consume=true,other=false,escape=false,custom=false,spelling='Authorization',urlLocal='',laterException=false}={}){
 const pool=[null],add=z=>(pool.push(z),pool.length-1),utf=s=>add({t:1,s}),cls=s=>add({t:7,i0:utf(s)}),nt=(n,d)=>add({t:12,i0:utf(n),i1:utf(d)});
 const ref=(o,n,d)=>add({t:10,i0:cls(o),i1:nt(n,d)}),lit=s=>add({t:8,i0:utf(s)});
 const owner='java/net/HttpURLConnection', clsname='fixture/SessionUse';
 const bsm=add({t:15,i0:ref(custom?'fixture/UnknownFactory':'java/lang/invoke/StringConcatFactory','makeConcatWithConstants','()V')});
 const bootstrap=[{mref:bsm,args:[lit('Bearer \u0001')]}];
 const dyn=add({t:18,i0:0,i1:nt('makeConcatWithConstants','(Ljava/lang/String;)Ljava/lang/String;')});
 const url=o=>[['ldc',lit(o+'/example')],['invokestatic',ref('java/net/URI','create','(Ljava/lang/String;)Ljava/net/URI;')],
   ['invokevirtual',ref('java/net/URI','toURL','()Ljava/net/URL;')]];
 const raw=urlLocal==='alternate'?[['iconst_0'],['ifeq',6],...url(origin),['astore_3'],['goto',5],...url('https://other.invalid'),['astore_3']]:url(origin);
 if(urlLocal){if(urlLocal!=='alternate')raw.push(['astore_3']);raw.push(['aload_3']);}
 raw.push(['invokevirtual',ref('java/net/URL','openConnection','()Ljava/net/URLConnection;')],['checkcast',cls(owner)],['astore_2'],
   ['aload_2'],['ldc',lit(spelling)],['aload_0'],['invokedynamic',dyn],['invokevirtual',ref(owner,'setRequestProperty','(Ljava/lang/String;Ljava/lang/String;)V')]);
 const site=raw.length-1;
 if(escape)raw.push(['aload_2'],['invokestatic',ref('fixture/Unknown','use','(Ljava/net/URLConnection;)V')]);
 if(consume)raw.push([other?'aload_1':'aload_2'],['invokevirtual',ref(owner,'getResponseCode','()I')],['pop']);
 raw.push(['return']);
 const exceptions=laterException?[{start:site,end:site+1,handler:raw.length}]:[];
 if(laterException)raw.push(['astore_3'],['return']);
 const m={name:'fixture',exceptions,desc:'(Ljava/lang/String;Ljava/net/URLConnection;)V',access:8,__ins:raw.map(([name,...args],pc)=>({name,args,pc}))};
 return mcHeaderEvidence({pool,bootstrap,thisClass:clsname,methods:[m]},m,site);
}
test('same configured and consumed request, no unrelated URL text used',()=>{
 const actual=fixture();assert.equal(actual.sent,true);assert.equal(actual.audience,true);
 for(const origin of ['https://unrelated.invalid','https://api.minecraftservices.com.unrelated.invalid','http://api.minecraftservices.com','https://api.minecraftservices.com:8080','https://user@api.minecraftservices.com']){
   const h=fixture({origin});assert.equal(h.sent,true);assert.equal(h.audience,false,origin);}
});
test('constructing a header, or consuming a different connection, does not establish a send',()=>{
 assert.equal(fixture({consume:false}).sent,false);assert.equal(fixture({other:true}).sent,false);
});
test('even issuer metadata cannot clear unknown recipients, permissions, bootstrap or escapes',()=>{
 for(const opts of [{custom:true},{spelling:'Other-Header'},{escape:true}])assert.equal(fixture(opts).audience,false);
});
test('unreadable and escaping getters stay explicitly flagged, issuer and external flows are not combined',()=>{
 const entry=(over={})=>({ftype:'class',name:'fixture.class',invokes:[{owner:'net/minecraft/client/User',name:'getAccessToken'}],
   __tokf:{reads:1,other:[],outbound:new Set(),sites:new Set(),...over}});
 assert.equal(mcSessionRule({entries:[entry({other:['unknown helper']})]}).forceTier,'orange');
 assert.equal(mcSessionRule({entries:[{...entry(),__tokf:null}]}).forceTier,'orange');
 assert.equal(mcSessionRule({entries:[entry({issuer:true})]}).forceTier,'info');
 const mixed=mcSessionRule({entries:[entry({issuer:true}),entry({outbound:new Set(['verified transmission'])})]});assert.ok(!mixed.forceTier||mixed.forceTier==='red');
});

test('JVM local reused by a later catch does not erase the URL; multiple prior assignments remain unresolved',()=>{
 const control=fixture({urlLocal:'single',laterException:true});
 assert.equal(control.sent,true);assert.equal(control.audience,true);
 const mix=fixture({urlLocal:'alternate'});
 assert.equal(mix.sent,true);assert.ok(!mix.audience);
});
