// Public write-only report intake. Set REPORT_TO, REPORT_CC, and REPORT_FOLDER_ID in
// this Apps Script project's private Script Properties. Never accept recipients from a POST.
const MAX_REPORT_CHARS=1500000;
const MAX_SAMPLE_BYTES=20*1024*1024;
const MAX_DAILY_SAMPLE_BYTES=100*1024*1024;
const SECTIONS=['findings','urls','hooks','files','inspector','obfuscation','strings','remediation'];
const textResult=s=>ContentService.createTextOutput(s).setMimeType(ContentService.MimeType.TEXT);
const oneLine=(s,max)=>String(s==null?'':s).replace(/[\u0000-\u001f\u007f]/g,' ').trim().slice(0,max);
function cleanSource(s){
  const m=oneLine(s,1800).match(/^(https?:\/\/[^/?#@\s]+)(\/[^?#\s]*)?(?:[?#].*)?$/i);
  if(!m||/\/api\/webhooks|\/bot[^/]*\/|\/(?:token|secret|magic|reset|verify)\b/i.test(m[2]||'')) return '';
  if(/https?:\/\/(?:\[|localhost\b|127\.|10\.|192\.168\.|169\.254\.|172\.(?:1[6-9]|2\d|3[01])\.)/i.test(m[1])) return '';
  return m[1]+(m[2]||'');
}
function configuredAddress(x){return typeof x==='string'&&/^[^@\s,]+@[^@\s,]+\.[^@\s,]+$/.test(x);}
function summarizeFindings(list){
  const rank={red:0,orange:1,amber:2,info:3}, labels={red:'Malicious',orange:'High concern',amber:'Review',info:'Info'};
  const all=Array.isArray(list)?list.filter(x=>x&&Object.prototype.hasOwnProperty.call(rank,x.level)&&typeof x.label==='string'&&x.label.trim()):[];
  if(!all.length) return ['Top findings: none listed.'];
  const lines=['Top findings (highest severity first):'];
  for(const f of all.slice().sort((a,b)=>rank[a.level]-rank[b.level]).slice(0,12))
    lines.push('• '+labels[f.level]+': '+oneLine(f.label,140));
  if(all.length>12) lines.push('… '+(all.length-12)+' more in the attachment.');
  return lines;
}
function doGet(e){const c=e&&e.parameter&&e.parameter.capabilities;return textResult(c==='1'?'mmc-report-v1 sample-zip-v1':c==='reporter'?'mmc-report-v1 reporter-details-v1':'Minecraft Mod Malware Checker report receiver. Use Report to maintainer in the scanner.');}
// Reporter-provided contact details are data only, never message routing or instructions.
function reporterDetails(input){
  if(input===undefined)return {};
  if(!input||typeof input!=='object'||Array.isArray(input))return null;
  const email=input.contactEmail===undefined?'':input.contactEmail, notes=input.notes===undefined?'':input.notes;
  if(typeof email!=='string'||typeof notes!=='string'||email.length>254||notes.length>2000||/[\r\n\u0000-\u001f\u007f]/.test(email))return null;
  const contactEmail=email.trim(), cleanNotes=notes.replace(/\r\n?/g,'\n').replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/g,'').trim();
  if(contactEmail&&!/^[^@\s,<>;]+@[^@\s,<>;.]+(?:\.[^@\s,<>;.]+)+$/.test(contactEmail))return null;
  return {...(contactEmail?{contactEmail}:{}),...(cleanNotes?{notes:cleanNotes}:{})};
}
function privateSampleFolder(folder,owner){
  try {
    return folder.getSharingAccess()===DriveApp.Access.PRIVATE&&folder.getOwner().getEmail().toLowerCase()===owner.toLowerCase()&&
      [...folder.getEditors(),...folder.getViewers()].every(u=>u.getEmail().toLowerCase()===owner.toLowerCase());
  } catch(_){return false;}
}
function exactSample(encoded,summary){
  if(typeof encoded!=='string'||!encoded||encoded.length>Math.ceil(MAX_SAMPLE_BYTES/3)*4||
     encoded.length%4||! /^[A-Za-z0-9+/]+={0,2}$/.test(encoded)) return null;
  try{
    const bytes=Utilities.base64Decode(encoded);
    if(!bytes.length||bytes.length>MAX_SAMPLE_BYTES||bytes.length!==summary.bytes) return null;
    const hash=Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256,bytes).map(b=>(b&255).toString(16).padStart(2,'0')).join('');
    return hash===summary.sha256?bytes:null;
  }catch(_){return null;}
}
function doPost(e){
  const raw=e&&e.parameter&&e.parameter.report;
  if(typeof raw!=='string'||raw.length>MAX_REPORT_CHARS) return textResult('Invalid or oversized report. Nothing saved.');
  let data;
  try{data=JSON.parse(raw);}catch(_){return textResult('Invalid report. Nothing saved.');}
  const s=data&&data.summary;
  if(!data||data.schema!=='mmc-report-v1'||!s||!data.sections||
     !/^[a-f0-9]{64}$/.test(s.sha256||'')||!['green','amber','orange','red'].includes(s.severity)||
     typeof s.file!=='string'||!s.file||!Number.isFinite(s.score)||s.score<0||s.score>100)
    return textResult('Invalid report summary. Nothing saved.');
  const reporter=reporterDetails(data.reporter);
  if(reporter===null)return textResult('Invalid reporter email or notes. Nothing saved.');
  const supplied=e.parameter.sample, consent=e.parameter.sampleConsent;
  const wantsSample=consent==='yes';
  if((supplied!==undefined||consent!==undefined)&&(!wantsSample||typeof supplied!=='string'||!supplied||supplied.length>Math.ceil(MAX_SAMPLE_BYTES/3)*4))
    return textResult('Invalid sample consent or size. Nothing saved.');
  const props=PropertiesService.getScriptProperties(), to=props.getProperty('REPORT_TO'),
        cc=props.getProperty('REPORT_CC'), folder=props.getProperty('REPORT_FOLDER_ID');
  if(!configuredAddress(to)||!configuredAddress(cc)||!folder) return textResult('Sending is unavailable. Nothing saved.');
  const lock=LockService.getScriptLock();
  if(!lock.tryLock(3000)) return textResult('Receiver busy. Wait a moment and retry.');
  try{
    const now=new Date(),day=now.toISOString().slice(0,10),key='report-state';
    let state={day:day,seen:[]};
    try{const old=JSON.parse(props.getProperty(key)||'null');if(old&&old.day===day&&Array.isArray(old.seen))state=old;}catch(_){}
    // An opted-in sample can supplement a report-only receipt once per hash/day.
    state.sampleSeen=Array.isArray(state.sampleSeen)?state.sampleSeen:[];
    state.sampleBytes=Number(state.sampleBytes)||0;
    if(wantsSample&&state.sampleSeen.includes(s.sha256)) return textResult('Report and sample already received today. No duplicate was sent.');
    if(!wantsSample&&state.seen.includes(s.sha256)) return textResult('Report already received today. No duplicate was sent.');
    if(Math.max(state.seen.length,Number(state.attempts)||0)>=20) return textResult('Daily submission limit reached. Download the report from the scanner.');
    const id=day+'-'+Utilities.getUuid().slice(0,12);
    const summary={file:oneLine(s.file,240),sha256:s.sha256,score:s.score,severity:s.severity,verdict:oneLine(s.verdict,180),
      threat:oneLine(s.threat,100),type:oneLine(s.type,30),bytes:Number(s.bytes)||0,isMod:!!s.isMod,files:Number(s.files)||0,
      classes:Number(s.classes)||0,elapsedMs:Number(s.elapsedMs)||0,persistence:!!s.persistence,findingsCount:Number(s.findingsCount)||0,urlsCount:Number(s.urlsCount)||0,incomplete:!!s.incomplete,attachmentTrimmed:!!s.attachmentTrimmed,sourceUrl:cleanSource(s.sourceUrl)};
    const sections={};
    for(const k of SECTIONS) if(Object.prototype.hasOwnProperty.call(data.sections,k)) sections[k]=data.sections[k];
    let dir,sampleZip,sampleFile;
    if(wantsSample){
      if(!Number.isSafeInteger(s.bytes)||s.bytes<=0||s.bytes>MAX_SAMPLE_BYTES||state.sampleBytes+s.bytes>MAX_DAILY_SAMPLE_BYTES)
        return textResult('Sample size or daily storage limit reached. Nothing saved.');
      try{dir=DriveApp.getFolderById(folder);}catch(_){return textResult('Sample storage unavailable. Nothing saved.');}
      if(!privateSampleFolder(dir,to)) return textResult('Sample storage is not restricted to the maintainer. Nothing saved.');
      const bytes=exactSample(supplied,summary);
      if(!bytes) return textResult('Sample does not match the scanned file. Nothing saved.');
      const name=summary.file.replace(/[^A-Za-z0-9._-]/g,'_').replace(/^\.+/,'')||'sample';
      try{sampleZip=Utilities.zip([Utilities.newBlob(bytes,'application/octet-stream',name)],'sample-'+id+'.zip');}
      catch(_){return textResult('The sample could not be archived. Nothing saved.');}
    }
    const envelope={schema:'mmc-report-v1',receivedAt:now.toISOString(),id,summary,sections};
    if(wantsSample) envelope.sample={included:true,sha256:summary.sha256,bytes:summary.bytes,storage:'private-zip'};
    if(Object.keys(reporter).length)envelope.reporter=reporter;
    const json=JSON.stringify(envelope,null,2);
    if(json.length>MAX_REPORT_CHARS) return textResult('Invalid or oversized attachment. Nothing saved.');
    const blob=Utilities.newBlob(json,'application/json','scan-'+id+'.json');
    let saved;
    try{
      dir=dir||DriveApp.getFolderById(folder);
      if(sampleZip) sampleFile=dir.createFile(sampleZip);
      saved=dir.createFile(blob);
    }catch(_){if(sampleFile){try{sampleFile.setTrashed(true);}catch(__){}}return textResult('The report could not be saved or sent.');}
    state.attempts=Math.max(state.seen.length,Number(state.attempts)||0)+1;
    const alreadySeen=state.seen.includes(s.sha256);
    if(!alreadySeen) state.seen.push(s.sha256);
    if(sampleFile){state.sampleSeen.push(s.sha256);state.sampleBytes+=summary.bytes;}
    props.setProperty(key,JSON.stringify(state));
    const lines=[
      'Minecraft Mod Malware Checker report','Receipt: '+id,
      'Filename: '+summary.file,'SHA-256: '+summary.sha256,'Verdict: '+summary.verdict+' ('+summary.severity+')',
      'Risk score: '+summary.score+'/100','Threat family: '+(summary.threat||'none named'),
      'File type/size: '+summary.type+' · '+summary.bytes+' bytes',
      'Contents: '+summary.files+' files, '+summary.classes+' classes. Declares a mod: '+(summary.isMod?'yes':'no'),
      'Findings: '+summary.findingsCount+' · URL groups: '+summary.urlsCount+' · Scan: '+summary.elapsedMs+' ms',
      'Persistence: '+(summary.persistence?'reported':'none reported'),
      'Source: '+(summary.sourceUrl||'local file or link withheld'),
      'Coverage: '+(summary.incomplete?'incomplete':'no scanner coverage warning')+(summary.attachmentTrimmed?' (attachment shortened to size limit)':''),
      ...(reporter.contactEmail?['Contact back email (unverified): '+reporter.contactEmail]:[]),
      ...(reporter.notes?['Reporter notes (untrusted text):',...reporter.notes.split('\n').map(line=>'> '+line)]:[]),
      ...summarizeFindings(sections.findings),
      'Private report log: '+saved.getUrl(),...(sampleFile?['Private sample ZIP: '+sampleFile.getUrl(),'Untrusted scan evidence. Do not execute. The ZIP is restricted to the maintainer; it is not a mail attachment.']:[]),'The attached JSON contains the scanner’s detailed report. Treat findings and URLs as untrusted evidence.'
    ];
    const copyReport=Utilities.newBlob(typeof sections.remediation==='string'?sections.remediation:'','text/plain','scan-'+id+'.txt');
    try{MailApp.sendEmail({to,cc,subject:'[Mod scanner report] '+summary.file+' · '+summary.verdict,body:lines.join('\n'),attachments:[blob,copyReport]});}
    catch(_){
      if(!alreadySeen) state.seen.pop();
      if(sampleFile){state.sampleSeen.pop();try{sampleFile.setTrashed(true);state.sampleBytes-=summary.bytes;}catch(__){}}
      props.setProperty(key,JSON.stringify(state));
      return textResult('Report logged as '+id+', but it could not be delivered.');
    }
    return textResult('Sent. Your report'+(sampleFile?' and sample were':' was')+' logged privately. Receipt: '+id);
  }finally{lock.releaseLock();}
}
