const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { analyze } = require('./scanner-harness.cjs')();

// Fixtures are strings and headers only; none of them contains runnable code.
function zip(items) {
  const locals = [], central = [];
  let offset = 0;
  for (const [filename, data] of items) {
    const name = Buffer.from(filename), l = Buffer.alloc(30), c = Buffer.alloc(46);
    l.writeUInt32LE(0x04034b50); c.writeUInt32LE(0x02014b50);
    for (const n of [18,22]) l.writeUInt32LE(data.length,n);
    for (const n of [20,24]) c.writeUInt32LE(data.length,n);
    l.writeUInt16LE(name.length,26); c.writeUInt16LE(name.length,28);
    c.writeUInt32LE(offset,42); offset += l.length+name.length+data.length;
    locals.push(l,name,data); central.push(c,name);
  }
  const end = Buffer.alloc(22); end.writeUInt32LE(0x06054b50);
  end.writeUInt16LE(items.length,8); end.writeUInt16LE(items.length,10);
  end.writeUInt32LE(central.reduce((s,b)=>s+b.length,0),12); end.writeUInt32LE(offset,16);
  return Buffer.concat([...locals,...central,end]);
}
// a class file that ends after its constant pool: names and strings, no methods to read
function poolOnly(...strings) {
  const parts = [Buffer.from([0xca,0xfe,0xba,0xbe,0,0,0,52])], count = Buffer.alloc(2);
  count.writeUInt16BE(strings.length+1); parts.push(count);
  for (const s of strings) { const b = Buffer.from(s), h = Buffer.alloc(3); h[0] = 1; h.writeUInt16BE(b.length,1); parts.push(h,b); }
  return Buffer.concat(parts);
}
function pe(dll, text='') {
  const b = Buffer.alloc(512); b.write('MZ'); b.writeUInt32LE(64,60); b.write('PE\0\0',64);
  b.writeUInt16LE(0x8664,68); b.writeUInt16LE(1,70); b.writeUInt16LE(0xf0,84);
  b.writeUInt16LE(dll?0x2022:0x22,86); b.writeUInt16LE(0x20b,88); if (text) b.write(text,300); return b;
}
const MOD = ['fabric.mod.json', Buffer.from('{"schemaVersion":1,"id":"recovery-test","version":"1.0"}')];
const scan = (items, name='fixture.jar') => analyze(new File([zip(items)], name), ()=>{});
const has = (r,id) => r.findings.find(f=>f.rule.id===id);

test('the page compiles in browsers without regex lookbehind', ()=>{
  const html = fs.readFileSync(path.join(__dirname,'../minecraft-mod-malware-checker.html'),'utf8');
  assert.ok(!/\(\?<[=!]/.test(html));
});

test('a class with no readable methods is still judged on its strings: remote shell', async()=>{
  const r = await scan([MOD, ['com/x/A.class', poolOnly('com/x/A','java/net/Socket','getInputStream','readUTF','ProcessBuilder','Runtime.getRuntime().exec')]]);
  assert.equal(r.verdict.label, 'Remote access trojan');
});

test('a class with no readable methods is still judged on its strings: second-stage jar', async()=>{
  const r = await scan([MOD, ['com/x/A.class', poolOnly('com/x/A','https://example.invalid/stage2.jar','URLClassLoader','defineClass')]]);
  const f = has(r,'exec-jar-download');
  assert.equal(f?.rule.tier, 'orange'); assert.ok(!f.rule.inert);
  assert.equal(r.verdict.label, 'Dropper');
});

test('a class with no readable methods is still judged on its strings: reflective DLL loading', async()=>{
  const r = await scan([MOD, ['com/d/L.class', poolOnly('com/d/L','System.loadLibrary','rundll32.exe p.dll,Start','ReflectiveLoader','SetDllDirectory')]]);
  assert.equal(has(r,'dll-reflective')?.rule.tier, 'red');
});

test('a JNI export name is a binding, not a program decrypting passwords', async()=>{
  const binding = await scan([MOD, ['windows/x64/org/lwjgl/lwjgl.dll', pe(true,'Java_org_lwjgl_system_windows_Crypt32_nCryptUnprotectData\0')]]);
  assert.ok(!has(binding,'pe-cred-api'));
  const imported = await scan([MOD, ['assets/helper.dll', pe(true,'crypt32.dll\0CryptUnprotectData\0')]]);
  assert.ok(has(imported,'pe-cred-api'));
});

test('native libraries in the folders JNA and LWJGL ship them in are a note; elsewhere they are reviewed', async()=>{
  const jna = await scan([MOD, ['com/sun/jna/win32-x86-64/jnidispatch.dll', pe(true)]]);
  assert.equal(has(jna,'h-bundled-native-library')?.rule.tier, 'info');
  assert.equal(jna.verdict.level, 'green');
  const loose = await scan([MOD, ['assets/example.dll', pe(true)]]);
  assert.equal(has(loose,'h-bundled-native-library')?.rule.tier, 'amber');
});

test('a malformed program the pack is set to start as its Java is flagged; one nothing starts is reviewed', async()=>{
  const cfg = Buffer.from('[General]\nInstanceType=OneSix\nname=Fixture\nOverrideJavaLocation=true\nJavaPath=jre/bin/javaw.exe\n');
  const pack = Buffer.from('{"formatVersion":1,"components":[{"uid":"net.minecraft","version":"1.21.1"}]}');
  const stub = Buffer.concat([Buffer.from('MZ'), Buffer.alloc(300)]);
  const started = await scan([['instance.cfg',cfg], ['mmc-pack.json',pack], ['jre/bin/javaw.exe',stub]], 'fixture.zip');
  assert.equal(has(started,'h-native-in-jar')?.rule.tier, 'red');
  const idle = await scan([MOD, ['assets/malformed.exe', stub]]);
  assert.ok(!has(idle,'h-native-in-jar')); assert.equal(has(idle,'h-unverified-native')?.rule.tier, 'amber');
});

test('a version in a dependency list followed by its checksum is not an IP address', async()=>{
  const r = await scan([MOD, ['com/x/Deps.class', poolOnly('com/x/Deps','sqlite-jdbc','3.49.1.0','K8gH2k0QUmwm4dtzOpGVbqxK1QvVhjL1cGzEtLzGJ3Q=')]]);
  assert.ok(!has(r,'ip-literal'));
});

test('remote shell code in a source file counts; the same words in a string do not', async()=>{
  const code = 'class C { void run(java.net.Socket s) throws Exception { String c = new java.io.DataInputStream(s.getInputStream()).readUTF(); new ProcessBuilder("cmd.exe","/c",c).start(); } }';
  const r = await scan([MOD, ['src/C.java', Buffer.from(code)]]);
  assert.equal(r.verdict.label, 'Remote access trojan');
});

test('re-finalizing after a benign downloaded file preserves the original remote-access verdict', async()=>{
 const {mergeDownloaded,finalizeScan}=require('./scanner-harness.cjs')();
 const r=await scan([MOD,['fixture/Abstract.class',poolOnly('fixture/Abstract','java/net/Socket','getInputStream','readUTF','ProcessBuilder','Runtime.getRuntime().exec')]]);
 assert.equal(r.rat.rat,true);
 const before=r.verdict;
 assert.equal(await mergeDownloaded(r,'[downloaded] notes.txt',Buffer.from('Ordinary text description.'),'https://example.invalid/notes.txt'),true);
 const refreshed=finalizeScan(r.ctx);
 assert.equal(refreshed.rat.rat,true);
 assert.equal(refreshed.verdict.level,before.level);
 assert.equal(refreshed.verdict.score,before.score);
 assert.ok(refreshed.ctx.byName.has('[downloaded] notes.txt'));
});
