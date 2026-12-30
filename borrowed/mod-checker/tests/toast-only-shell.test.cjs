const {test}=require('node:test'), assert=require('node:assert/strict');
const {classifyShellArgv,analyze}=require('./scanner-harness.cjs')();
// Inert script text used only to test the static parser, never sent to PowerShell.
const lines=[
  '[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType=WindowsRuntime] > $null',
  '$xml = [Windows.UI.Notifications.ToastNotificationManager]::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02)',
  "$text = $xml.GetElementsByTagName('text')",
  "$text.Item(0).AppendChild($xml.CreateTextNode('Fixture title')) > $null",
  "$text.Item(1).AppendChild($xml.CreateTextNode('Fixture body')) > $null",
  '$toast = [Windows.UI.Notifications.ToastNotification]::new($xml)',
  "$notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('Fixture App')",
  '$notifier.Show($toast)',
];
const argv=(script=lines.join(';'))=>['powershell.exe','-NoProfile','-NonInteractive','-EncodedCommand',Buffer.from(script,'utf16le').toString('base64')];
test('fixed WinRT-only notification whose text is bounded literal data qualifies',()=>{
  assert.equal(classifyShellArgv(argv()),'fixed-local-toast');
});
test('extra statements, unknown script or nonliteral text cannot qualify',()=>{
  const changed = [...lines];
  changed[4]=changed[4].replace("'Fixture body'",'$unknown');
  for(const a of [argv(changed.join(';')),argv(lines.join(';')+';Get-Host'),argv('Get-Host'),
   ['cmd.exe','/c',...argv()],argv().slice(0,4),[...argv(),'-NoLogo'],argv(lines.join(';').replace('Fixture title','Fixture title ◯'))]){
    assert.notEqual(classifyShellArgv(a),'fixed-local-toast');
  }
});
function archive(files){
 const local=[],central=[];let offset=0;
 for(const [path,data] of Object.entries(files)){
  const name=Buffer.from(path),body=Buffer.from(data),l=Buffer.alloc(30),c=Buffer.alloc(46);
  l.writeUInt32LE(0x04034b50);c.writeUInt32LE(0x02014b50);
  l.writeUInt16LE(name.length,26);c.writeUInt16LE(name.length,28);c.writeUInt32LE(offset,42);
  for(const v of [18,22])l.writeUInt32LE(body.length,v);
  for(const v of [20,24])c.writeUInt32LE(body.length,v);
  local.push(l,name,body);central.push(c,name);offset+=l.length+name.length+body.length;
 }
 const e=Buffer.alloc(22);e.writeUInt32LE(0x06054b50);
 e.writeUInt16LE(central.length/2,8);e.writeUInt16LE(central.length/2,10);
 e.writeUInt32LE(central.reduce((n,b)=>n+b.length,0),12);e.writeUInt32LE(offset,16);
 return Buffer.concat([...local,...central,e]);
}

test('archive-level toast only clears the shell warning, not independent unknown shell work',async()=>{
 const src=a=>'class Toast { void notifyLocal() throws Exception { new ProcessBuilder('+a.map(x=>JSON.stringify(x)).join(', ')+').start(); } }';
 const files={'fabric.mod.json':'{"schemaVersion":1,"id":"toastfixture","version":"1"}','src/Toast.java':src(argv())};
 const analyzeFiles=f=>analyze(new File([archive(f)],'fixture.jar'),()=>{});
 const shell=r=>r.findings.find(f=>f.rule.id==='exec-powershell')?.rule?.tier;
 assert.equal(shell(await analyzeFiles(files)),undefined);
 const other='class Unresolved { void run(String input) throws Exception { Runtime.getRuntime().exec("cmd.exe /c " + input); } }';
 assert.equal(shell(await analyzeFiles({...files,'src/Unresolved.java':other})),'red');
 assert.equal(shell(await analyzeFiles({...files,'src/Toast.java':src(argv(lines.join(';')+';Get-Host'))})),'red');
});
const word=x=>Buffer.from([x>>8,x&255]),long=x=>Buffer.from([0,0,x>>8,x&255]);
const join=(...x)=>Buffer.concat(x.map(a=>Buffer.isBuffer(a)?a:Buffer.from(a)));
const op=(n,x)=>join([n],word(x));
const child='fixture/DiskQuery',parent='fixture/JobReader',desc='([Ljava/lang/String;)Ljava/io/BufferedReader;';
function metadataClass(owner,base,method,descriptor,access,make){
 const cp=[],add=x=>(cp.push(x),cp.length),u=s=>add(join([1],word(Buffer.byteLength(s)),Buffer.from(s)));
 const cls=s=>add(join([7],word(u(s)))),str=s=>add(join([8],word(u(s))));
 const ref=(o,n,d)=>add(join([10],word(cls(o)),word(add(join([12],word(u(n)),word(u(d)))))));
 const name=cls(owner),superName=cls(base),m=u(method),d=u(descriptor),ca=u('Code');
 const program=make({cls,str,ref}),attr=join(word(8),word(3),long(program.length),program,word(0),word(0));
 // Non-executing class-file test input for the scanner; never loaded by a JVM.
 return join([0xca,0xfe,0xba,0xbe,0,0,0,52],word(cp.length+1),...cp,word(33),word(name),word(superName),
   word(0),word(0),word(1),word(access),word(m),word(d),word(1),word(ca),long(attr.length),attr,word(0));
}

test('compiled JVM toast obeys the same proof, and an unproven second launch stays red',async()=>{
 const pb='java/lang/ProcessBuilder';
 const make=(args,other)=>metadataClass('fixture/Toast','java/lang/Object','notifyLocal','()V',9,({cls,str,ref})=>{
   const call=(a)=>join(op(0xbb,cls(pb)),[0x59,3+a.length],op(0xbd,cls('java/lang/String')),
     ...a.map((s,i)=>[0x59,3+i,0x12,str(s),0x53]),
     op(0xb7,ref(pb,'<init>','([Ljava/lang/String;)V')),op(0xb6,ref(pb,'start','()Ljava/lang/Process;')),[0x57]);
   return join(call(args),...(other?[call(other)]:[]),[0xb1]);
 });
 const run=async b=>(await analyze(new File([archive({'fabric.mod.json':'{"schemaVersion":1,"id":"toastfixture","version":"1"}','fixture/Toast.class':b})],'fixture.jar'),()=>{})).findings.find(x=>x.rule.id==='exec-powershell')?.rule.tier;
 assert.equal(await run(make(argv())),undefined);
 assert.equal(await run(make(argv(),['cmd.exe','/c','unknown-fixture-task'])),'red');
});

const chatFromInput=()=>lines.map((step,i)=>i===3||i===4
  ?step.replace(/CreateTextNode\('[^']+'\)/,'CreateTextNode([Console]::ReadLine())'):step);
test('a fixed local toast may receive dynamic chat exclusively as standard input text',async()=>{
 const safe=argv(chatFromInput().join(';'));
 assert.equal(classifyShellArgv(safe),'fixed-local-toast');
 const source='class ToastChat { void show(String chat) throws Exception { Process p = new ProcessBuilder('+safe.map(x=>JSON.stringify(x)).join(', ')+').start(); p.getOutputStream().write(chat.getBytes()); } }';
 const r=await analyze(new File([archive({'src/ToastChat.java':source})],'fixture.jar'),()=>{});
 assert.equal(r.findings.find(f=>f.rule.id==='exec-powershell'),undefined);
});
test('reading chat from standard input does not grant other uses or command paths',()=>{
 const good=chatFromInput();
 const changes=[
   [...good,'Get-Host'],
   good.map((s,i)=>i===4?s.replace('CreateTextNode','SetAttribute'):s),
   good.map((s,i)=>i===6?s.replace("'Fixture App'",'[Console]::ReadLine()'):s),
   good.map((s,i)=>i===4?lines[i]:s),
 ];
 for(const x of changes)assert.notEqual(classifyShellArgv(argv(x.join(';'))),'fixed-local-toast');
});

test('a verified notification-only format is distinct from a broader shell script',()=>{
 const n=require('./scanner-harness.cjs')();
 const st=[
  '[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType=WindowsRuntime] > $null',
  '$template = [Windows.UI.Notifications.ToastNotificationManager]::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02)',
  '$xml = New-Object Windows.Data.Xml.Dom.XmlDocument',
  '$xml.LoadXml($template.GetXml())',
  "$texts = $xml.GetElementsByTagName('text')",
  "$texts.Item(0).AppendChild($xml.CreateTextNode('%s')) > $null",
  "$texts.Item(1).AppendChild($xml.CreateTextNode('%s')) > $null",
  '$toast = [Windows.UI.Notifications.ToastNotification]::new($xml)',
  "$notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('%s')",
  '$notifier.Show($toast)',
 ];
 const argument=l=>'powershell.exe -ExecutionPolicy Bypass -Command "'+l.join(';')+';"';
 assert.equal(n.isLegacyToastFormat(argument(st)),true);
 assert.equal(n.isLegacyToastFormat(argument([...st,'Get-Host'])),false);
 assert.equal(n.isLegacyToastFormat(argument(st.map((s,i)=>i===5?s.replace('CreateTextNode','LoadXml'):s))),false);
 // A source-level string or an API name without the compiled argument proof is not enough.
 assert.equal(n.compiledToastVulnerability({methods:[],pool:[]}),null);
});
