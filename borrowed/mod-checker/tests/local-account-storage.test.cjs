const {test}=require('node:test');
const assert=require('node:assert/strict');
const {mcAccountSavePath,mcSessionRule}=require('./scanner-harness.cjs')();
function localRecords({filename='.account-data.json',source='gameDirectory',writer=true,persist=true}={}){
 const pool=[null],add=r=>(pool.push(r),pool.length-1),u=s=>add({t:1,s}),cl=s=>add({t:7,i0:u(s)});
 const ref=(o,n,d,t=10)=>add({t,i0:cl(o),i1:add({t:12,i0:u(n),i1:u(d)})});
 const lit=s=>add({t:8,i0:u(s)}), method=(name,rows)=>({name,desc:'()V',__ins:rows.map(([name,...args],pc)=>({name,args,pc}))});
 const type='Lnet/minecraft/client/Minecraft;',home='net/minecraft/client/Minecraft',owner='inert/AccountSettings',w='com/google/gson/stream/JsonWriter';
 const field=ref(owner,'path','Ljava/nio/file/Path;',9);
 const init=method('<clinit>',[
  ['invokestatic',ref(home,'getInstance','()'+type)],['getfield',ref(home,source,'Ljava/io/File;',9)],
  ['invokevirtual',ref('java/io/File','toPath','()Ljava/nio/file/Path;')],['ldc',lit(filename)],
  ['invokeinterface',ref('java/nio/file/Path','resolve','(Ljava/lang/String;)Ljava/nio/file/Path;',11)],['putstatic',field],['return']
 ]);
 const save=method('write',[
  ['new',cl(w)],['dup'],['getstatic',field],['getstatic',ref('java/nio/charset/StandardCharsets','UTF_8','Ljava/nio/charset/Charset;',9)],
  ['iconst_0'],['anewarray',cl('java/nio/file/OpenOption')],
  ['invokestatic',ref('java/nio/file/Files',writer?'newBufferedWriter':'unrecognizedWriter','(Ljava/nio/file/Path;Ljava/nio/charset/Charset;[Ljava/nio/file/OpenOption;)Ljava/io/BufferedWriter;')],
  ['invokespecial',ref(w,'<init>','(Ljava/io/Writer;)V')],
  ...(persist?[['aconst_null'],['aconst_null'],['invokestatic',ref('net/minecraft/util/GsonHelper','writeValue','(Lcom/google/gson/stream/JsonWriter;Lcom/google/gson/JsonElement;Ljava/util/Comparator;)V')]]:[]),['return']
 ]);
 return {pool,thisClass:owner,fields:[{access:0x18,name:'path',desc:'Ljava/nio/file/Path;'}],methods:[init,save]};
}
test('local account context requires a known Minecraft directory and actual JDK/JSON writes',()=>{
 assert.equal(mcAccountSavePath(localRecords()),'.account-data.json');
 for(const fixture of [{filename:'../../elsewhere.json'},{source:'unknownDirectory'},{writer:false},{persist:false}]){
  assert.equal(mcAccountSavePath(localRecords(fixture)),'');
 }
});
test('unresolved crypto and credential transfer remain red without verified local account context',()=>{
 const entry=(f)=>({ftype:'class',name:'inert.class',invokes:[{owner:'net/minecraft/client/User',name:'getAccessToken'}],
  __tokf:{reads:1,other:[],outbound:new Set(),...f}});
 for(const f of [{hidden:true,join:true},{hidden:true,join:true,outbound:new Set(['external sink'])}]){
  const got=mcSessionRule({entries:[entry(f)]});
  assert.ok(got&&(!got.forceTier||got.forceTier==='red'));
 }
});
