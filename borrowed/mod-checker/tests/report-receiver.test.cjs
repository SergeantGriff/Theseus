const {test}=require('node:test'),assert=require('node:assert/strict'),vm=require('node:vm'),fs=require('node:fs'),crypto=require('node:crypto');
const src=fs.readFileSync(require('node:path').join(__dirname,'../reporting/Code.gs'),'utf8');
function fixture(configured=true,{failOnce=false,privateFolder=true}={}){
 const props=new Map(configured?[['REPORT_TO','owner@example.org'],['REPORT_CC','dot@example.net'],['REPORT_FOLDER_ID','private-folder']]:[]);
 const writes=[],mail=[],owner={getEmail:()=> 'owner@example.org'},lock={tryLock:()=>true,releaseLock(){}};
 const global={PropertiesService:{getScriptProperties:()=>({getProperty:k=>props.get(k),setProperty:(k,v)=>props.set(k,v)})},
 LockService:{getScriptLock:()=>lock},Utilities:{getUuid:()=>String(writes.length+1).padStart(12,'0'),newBlob:(data,type,name)=>({data,type,name}),base64Decode:s=>[...Buffer.from(s,'base64')],DigestAlgorithm:{SHA_256:'sha256'},computeDigest:(algo,bytes)=>[...crypto.createHash(algo).update(Buffer.from(bytes)).digest()],zip:(blobs,name)=>({blobs,name,type:'application/zip'})},
 DriveApp:{Access:{PRIVATE:'private'},getFolderById:()=>({getSharingAccess:()=>privateFolder?'private':'anyone',getOwner:()=>owner,getEditors:()=>[],getViewers:()=>[],createFile:b=>{writes.push(b);return {getUrl:()=> 'https://drive.google.com/private-file/'+b.name,setTrashed(){}};}})},
 MailApp:{sendEmail:m=>{if(failOnce){failOnce=false;throw Error("temporary mail failure");}mail.push(m);}},ContentService:{MimeType:{TEXT:'txt'},createTextOutput:text=>({text,setMimeType(){return this;}})}};
 const call=vm.runInNewContext(src+'\n;doPost',global);
 return {writes,mail,call:(data,extra={})=>call({parameter:{report:JSON.stringify(data),...extra}}).text};
}
const payload={schema:'mmc-report-v1',summary:{file:'demo.jar',sha256:'a'.repeat(64),score:37,severity:'amber',verdict:'Review',sourceUrl:'https://example.org/demo.jar?token=example'},sections:{findings:[],urls:[],hooks:[],files:[],inspector:{},obfuscation:[],strings:[],remediation:'SCAN REPORT — test contents'},to:'attacker@example.org'};
test('stores one attachment and emails fixed recipients only',()=>{
 const x=fixture();assert.match(x.call(payload),/Sent/);
 assert.equal(x.writes.length,1);assert.equal(x.mail.length,1);
 assert.equal(x.mail[0].attachments.length,2);
 assert.match(x.mail[0].attachments[1].name,/\.txt$/);
 assert.equal(x.mail[0].attachments[1].data,payload.sections.remediation);
 assert.equal(x.mail[0].to,'owner@example.org');assert.equal(x.mail[0].cc,'dot@example.net');
 assert.match(x.mail[0].body,/37\/100/);assert.doesNotMatch(x.mail[0].body,/token=/);
 assert.doesNotMatch(x.mail[0].attachments[0].data,/attacker@example.org/);
 assert.match(x.call(payload),/already received/);assert.equal(x.mail.length,1);
});
test('malformed hash and missing deployment configuration never send',()=>{
 const a=fixture(false);assert.match(a.call(payload),/unavailable/);assert.equal(a.mail.length,0);
 const b=fixture();assert.match(b.call({...payload,summary:{...payload.summary,sha256:'no'}}),/invalid/i);assert.equal(b.writes.length,0);
});
test('puts prioritized findings and coverage in the plain-text email',()=>{
 const x=fixture(), findings=[
  {id:'f-info',level:'info',label:'Uses mixins'},
  {id:'f-red',level:'red',label:'Executable launch evidence',evidence:[{summary:'never echo example secret'}]},
  {id:'f-amber',level:'amber',label:'Native library review'}];
 x.call({...payload,sections:{...payload.sections,findings}});
 const body=x.mail[0].body;
 assert.match(body,/Top findings/);
 assert.ok(body.indexOf('Executable launch evidence')<body.indexOf('Native library review'));
 assert.match(body,/Uses mixins/);
 assert.doesNotMatch(body,/never echo example secret/);
});

test('a real mail failure can be retried immediately without a false duplicate receipt',()=>{
 const x=fixture(true,{failOnce:true});
 assert.match(x.call(payload),/could not be delivered/);
 assert.equal(x.mail.length,0);
 assert.match(x.call(payload),/^Sent/);
 assert.equal(x.mail.length,1);
 assert.match(x.call(payload),/already received/);
 assert.equal(x.mail.length,1);
});
const sample=Buffer.from('harmless test sample');
const samplePayload={...payload,summary:{...payload.summary,file:'sample.txt',bytes:sample.length,sha256:crypto.createHash('sha256').update(sample).digest('hex')}};
const sampleFields={sampleConsent:'yes',sample:sample.toString('base64')};
test('opted-in exact sample is archived privately and emailed as a link, not an executable attachment',()=>{
 const x=fixture();assert.match(x.call(samplePayload,sampleFields),/report and sample were logged privately/);
 assert.equal(x.writes.length,2);assert.equal(x.mail[0].attachments.length,2);
 const zip=x.writes.find(a=>a.type==='application/zip');assert.ok(zip);assert.equal(zip.blobs[0].name,'sample.txt');assert.deepEqual(Buffer.from(zip.blobs[0].data),sample);
 assert.match(x.mail[0].body,/Private sample ZIP:/);assert.doesNotMatch(x.mail[0].attachments[0].data,/harmless test sample/);
 assert.match(x.call(samplePayload,sampleFields),/Report and sample already received today/);assert.equal(x.mail.length,1);
});
test('an existing report-only submission may be supplemented once with a sample',()=>{
 const x=fixture();assert.match(x.call(samplePayload),/^Sent/);assert.match(x.call(samplePayload,sampleFields),/report and sample were logged privately/);
 assert.equal(x.writes.filter(a=>a.type==='application/zip').length,1);
});
test('missing consent, mismatched bytes and shared storage never save a sample',()=>{
 for(const [x,extras] of [[fixture(),{sample:sampleFields.sample}],[fixture(),{...sampleFields,sample:Buffer.from('different').toString('base64')}],[fixture(true,{privateFolder:false}),sampleFields]]){
   assert.doesNotMatch(x.call(samplePayload,extras),/^Sent/);assert.equal(x.writes.length,0);assert.equal(x.mail.length,0);
 }
});
test('reporter contact and notes appear in private log and email body but never change recipients',()=>{
 const x=fixture();const reporter={contactEmail:'reporter@example.net',notes:'Possible false positive.\nPlease review the archive.',to:'unexpected@example.net'};
 assert.match(x.call({...payload,reporter}),/^Sent/);assert.equal(x.mail[0].to,'owner@example.org');assert.equal(x.mail[0].cc,'dot@example.net');
 assert.match(x.mail[0].body,/Contact back email \(unverified\): reporter@example.net/);assert.match(x.mail[0].body,/> Please review the archive\./);
 assert.deepEqual(JSON.parse(x.mail[0].attachments[0].data).reporter,{contactEmail:reporter.contactEmail,notes:reporter.notes});
});
test('invalid contact header syntax and oversized notes are rejected without storing or sending',()=>{
 for(const reporter of [{contactEmail:'fake@example.net\nBcc: other@example.org'},{notes:'x'.repeat(2001)},{contactEmail:42}]){
 const x=fixture();assert.match(x.call({...payload,reporter}),/Invalid reporter/);assert.equal(x.writes.length,0);assert.equal(x.mail.length,0);}
});
