const { test } = require('node:test');
const assert = require('node:assert/strict');
const { buildSubmissionReport, normalizeReportEndpoint } = require('./scanner-harness.cjs')();
const r={ctx:{file:'example.jar',sha256:'a'.repeat(64),kind:'jar',entries:[
 {name:'main.class',size:256,strings:['example'],bytes:new Uint8Array([1,2])}],
 parseErrors:[],hidden:[{label:'Found hidden behavior'}],rawIOCs:[],notes:[]},
 verdict:{label:'Worth a look',level:'amber',score:33},findings:[{rule:{id:'sample',tier:'amber',name:'Sample finding'},
 hits:[{s:'main.class',v:'password=not-for-upload https://discord.com/api/webhooks/123/token123'}]}],
 urls:[],hooks:[],obf:[],src:{url:'https://example.org/download/example.jar?token=secret#ref'}};
test('projects report sections and omits file bytes',()=>{
 const out=buildSubmissionReport(r);
 assert.equal(out.summary.sha256,r.ctx.sha256);
 assert.equal(out.summary.score,33);
 assert.deepEqual(Object.keys(out.sections),['findings','urls','hooks','files','inspector','obfuscation','strings','remediation']);
 assert.equal(out.sections.findings[0].id,'sample');
 assert.equal(out.sections.files[0].bytes,undefined);
});
test('redacts signed URL details and obvious credentials',()=>{
 const out=buildSubmissionReport(r);
 assert.equal(out.summary.sourceUrl,'https://example.org/download/example.jar');
 assert.doesNotMatch(JSON.stringify(out),/not-for-upload|token123|token=secret/);
});
test('rejects forged or non-HTTPS upload settings',()=>{
 assert.equal(normalizeReportEndpoint('https://script.google.com/macros/s/Deployment_id-123/exec'),'https://script.google.com/macros/s/Deployment_id-123/exec');
 for(const url of ['http://script.google.com/macros/s/1/exec','https://script.google.com.bad/macros/s/1/exec','https://script.google.com/macros/s/id/exec?x=1','']) assert.equal(normalizeReportEndpoint(url),'');
});
test('submits in background without cookies and requires a confirmed receipt',async()=>{
 const {sendSubmissionRequest}=require('./scanner-harness.cjs')();
 const url='https://script.google.com/macros/s/Deployment_id-123/exec';
 const run=body=>sendSubmissionRequest(url,'{"test":true}',async(actual,opts)=>{
   assert.equal(actual,url); assert.equal(opts.method,'POST'); assert.equal(opts.credentials,'omit');
   assert.equal(opts.body.get('report'),'{"test":true}');
   return {ok:true,text:async()=>body};
 });
 assert.equal(await run('Sent. Your report was logged privately. Receipt: 2026-12-10-ca902499-bde'),'sent');
 assert.equal(await run('Report already received today. No duplicate was sent.'),'duplicate');
 await assert.rejects(run('Report logged as x, but it could not be delivered.'),/logged/);
 await assert.rejects(run('<html>sign in</html>'),/confirm/);
});
test('sample submission requires compatible receiver and confirms sample receipt separately',async()=>{
 const {sendSubmissionRequest}=require('./scanner-harness.cjs')();
 const url='https://script.google.com/macros/s/Deployment_id-123/exec';
 const calls=[];
 const request=async(actual,opts)=>{calls.push({actual,opts});return {ok:true,text:async()=>opts.method==='GET'?'mmc-report-v1 sample-zip-v1':'Sent. Your report and sample were logged privately. Receipt: test-1'};};
 assert.equal(await sendSubmissionRequest(url,'{"test":true}',request,'YWJj'),'sent');
 assert.equal(calls.length,2);assert.equal(calls[1].opts.body.get('sampleConsent'),'yes');assert.equal(calls[1].opts.body.get('sample'),'YWJj');
 let posts=0;
 await assert.rejects(sendSubmissionRequest(url,'{}',async(u,o)=>{if(o.method==='POST')posts++;return {ok:true,text:async()=> 'old receiver'};},'YWJj'),/sample/i);
 assert.equal(posts,0);
});

test('only the exact original bytes are eligible for sample upload',async()=>{
 const {encodeReportSample}=require('./scanner-harness.cjs')();const bytes=Buffer.from('harmless fixture');
 const file={size:bytes.length,arrayBuffer:async()=>Uint8Array.from(bytes).buffer};
 const summary={bytes:bytes.length,sha256:require('node:crypto').createHash('sha256').update(bytes).digest('hex')};
 assert.equal(await encodeReportSample(file,summary),bytes.toString('base64'));
 await assert.rejects(encodeReportSample(file,{...summary,sha256:'0'.repeat(64)}),/differs/);
 await assert.rejects(encodeReportSample({size:21*1024*1024,arrayBuffer(){throw Error('must not read');}},summary),/over 20 MiB/);
});
test('contact-back email and notes are optional and appear only in submitted preview',()=>{
 const {reportWithDetails}=require('./scanner-harness.cjs')();const base=JSON.stringify(buildSubmissionReport(r));
 assert.equal(JSON.parse(reportWithDetails(base,'','')).reporter,undefined);
 const filled=JSON.parse(reportWithDetails(base,'  reporter@example.net  ','First line\nSecond line'));
 assert.equal(filled.reporter.contactEmail,'reporter@example.net');assert.equal(filled.reporter.notes,'First line\nSecond line');
 assert.throws(()=>reportWithDetails(base,'fake@example.net\nBcc: other@example.org',''),/email/i);
 assert.throws(()=>reportWithDetails(base,'','x'.repeat(2001)),/notes/i);
});
test('receiver capability is verified before optionally sharing reporter details',async()=>{
 const {sendSubmissionRequest}=require('./scanner-harness.cjs')();const url='https://script.google.com/macros/s/Deployment_id-123/exec';
 let posts=0;const body=JSON.stringify({reporter:{contactEmail:'reporter@example.net'}});
 await assert.rejects(sendSubmissionRequest(url,body,async(u,o)=>{if(o.method==='POST')posts++;return {ok:true,text:async()=> 'old receiver'};}),/contact|notes|details/i);assert.equal(posts,0);
 assert.equal(await sendSubmissionRequest(url,body,async(u,o)=>({ok:true,text:async()=>o.method==='GET'?'mmc-report-v1 reporter-details-v1':'Sent. Your report was logged privately. Receipt: abc'})),'sent');
});
