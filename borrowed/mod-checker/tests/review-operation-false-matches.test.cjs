const {test}=require('node:test'),assert=require('node:assert/strict');
const {compiledDisabledHttpOutput,srcFileLeak,RULES}=require('./scanner-harness.cjs')();
function fixture({flag='iconst_0',method='GET',writeReceiver='', branch=false,handle=false}={}){
 const pool=[null], add=r=>(pool.push(r),pool.length-1),u=s=>add({t:1,s}),cl=s=>add({t:7,i0:u(s)});
 const r=(n,d,o='java/net/HttpURLConnection')=>add({t:10,i0:cl(o),i1:add({t:12,i0:u(n),i1:u(d)})});
 const lit=s=>add({t:8,i0:u(s)}),set=r('setDoOutput','(Z)V');
 if(handle)add({t:15,kind:5,i0:set});
 const nodes=[['aload_0'],[flag],['invokevirtual',set]];
 if(branch)nodes.push(['goto',-1]);
 if(method)nodes.push(['aload_0'],['ldc',lit(method)],['invokevirtual',r('setRequestMethod','(Ljava/lang/String;)V')]);
 nodes.push(['aload_0'],['invokevirtual',r('getInputStream','()Ljava/io/InputStream;')],['pop']);
 if(writeReceiver)nodes.push(['aload_0'],['invokevirtual',r('getOutputStream','()Ljava/io/OutputStream;',writeReceiver)],['pop']);
 nodes.push(['return']);
 return {pool,methods:[{name:'inert',desc:'()V',__ins:nodes.map(([name,...args],pc)=>({name,args,pc}))}]};
}
test('disabled output in a read-only HTTP texture path is not a body write',()=>{
 assert.equal(compiledDisabledHttpOutput(fixture({method:''})),true);
 assert.equal(compiledDisabledHttpOutput(fixture()),true);
 for(const row of [{flag:'iconst_1'},{method:'POST'},{writeReceiver:'java/net/HttpURLConnection'},{writeReceiver:'example/WrappedTransport'},{branch:true},{handle:true}]){
  assert.equal(compiledDisabledHttpOutput(fixture(row)),false,JSON.stringify(row));
 }
});
test('SourceFile placeholders do not identify an original class name',()=>{
 const check=e=>srcFileLeak({entries:[{name:'fixtures/a.class',sourceFile:e}]});
 assert.equal(check('SourceFile'),null);
 assert.equal(check('ActualArchiveWriter.java')?.hits.length,1);
});
test('ZIP stream class and real archive markers remain matched, not longer Java identifiers',()=>{
 const r=RULES.find(r=>r.id==='exfil-zip'), check=s=>new RegExp(r.pattern).test(s);
 for(const name of ['Ljava/util/zip/ZipOutputStream;','net/lingala/zip4j/ZipFile','createZipFile','archive upload'])assert.equal(check(name),true,name);
 assert.equal(check('replaceSaveCacheTexturesZipOutputStream'),false);
});
