const { test } = require('node:test');
const assert = require('node:assert/strict');
const { analyze } = require('./scanner-harness.cjs')();

function jar(items) {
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
// Header-only fixtures with no executable machine code.
function pe(dll) {
  const b=Buffer.alloc(512); b.write('MZ'); b.writeUInt32LE(64,60); b.write('PE\0\0',64);
  b.writeUInt16LE(0x8664,68); b.writeUInt16LE(1,70); b.writeUInt16LE(0xf0,84);
  b.writeUInt16LE(dll?0x2022:0x22,86); b.writeUInt16LE(0x20b,88); return b;
}
function elf(isPie=false) {
  const b=Buffer.alloc(160); b.set([0x7f,69,76,70,2,1,1]);
  b.writeUInt16LE(3,16); b.writeUInt16LE(62,18); b.writeUInt32LE(1,20);
  b.writeUInt32LE(64,32); b.writeUInt16LE(64,52); b.writeUInt16LE(56,54); b.writeUInt16LE(1,56);
  b.writeUInt32LE(isPie?3:1,64); return b;
}
function mach(type=6) {
  const b=Buffer.alloc(32); b.writeUInt32LE(0xfeedfacf); b.writeUInt32LE(0x1000007,4); b.writeUInt32LE(type,12);
  return b;
}
function fat(slice) {
  const b=Buffer.alloc(32+slice.length); b.writeUInt32BE(0xcafebabe); b.writeUInt32BE(1,4); b.writeUInt32BE(0x1000007,8);
  b.writeUInt32BE(32,16); b.writeUInt32BE(slice.length,20); slice.copy(b,32); return b;
}
function scan(name,data,extra=[]) {
  return analyze(new File([jar([['fabric.mod.json',Buffer.from('{"schemaVersion":1,"id":"native-test","version":"1.0"}')],[name,data],...extra])], 'fixture.jar'),()=>{});
}
const has=(res,id)=>res.findings.find(f=>f.rule.id===id);
for(const [name,b] of [['assets/example.dll',pe(true)],['assets/native-resource.bin',pe(true)],['bin/example.pyd',pe(true)],['bin/example.node',pe(true)],['lib/demo.so.2',elf()],['assets/demo.dylib',mach()],['assets/universal.jnilib',fat(mach(8))],['bin/extensionless',elf()]]) {
  test(name+' is reviewed, not declared malware by its presence',async()=>{
    const r=await scan(name,b);
    assert.ok(!has(r,'h-native-in-jar'), 'must not trigger hidden executable rule');
    assert.ok(!has(r,'h-raw-ioc'), 'declared ZIP entry must not also be flagged as raw smuggling');
    assert.equal(has(r,'h-bundled-native-library')?.rule.tier,'amber','must still be reviewed');
    assert.ok(!has(r,'h-ext-mismatch'));
  });
}
for(const [name,b] of [['assets/helper.exe',pe(false)],['assets/renamed.dll',pe(false)],['assets/pie.so',elf(true)],['assets/mac.dylib',mach(2)],['assets/universal.dylib',fat(mach(2))]]) {
  test(name+' is an executable but only Review without launch evidence',async()=>{
    const r=await scan(name,b);
    assert.equal(has(r,'h-bundled-native-program')?.rule.tier,'amber');
    assert.ok(!has(r,'h-raw-ioc'), 'declared ZIP entry must not also be flagged as raw smuggling');
    assert.ok(!has(r,'h-native-in-jar'));
  });
}
test('malformed MZ is not identified as an EXE',async()=>{
  const r=await scan('assets/malformed.exe',Buffer.from('MZ truncated'));
  assert.ok(!has(r,'h-bundled-native-program'));
  assert.equal(has(r,'h-unverified-native')?.rule.tier,'amber');
});
test('disguised image still flags independently',async()=>{
  const r=await scan('assets/photo.png',pe(true));
  assert.ok(has(r,'h-ext-mismatch'));
});
test('source directly runs the bundled executable',async()=>{
  const r=await scan('assets/helper.exe',pe(false),[['src/Launch.java',Buffer.from('class Launch { void f() throws Exception { Runtime.getRuntime().exec("helper.exe"); } }')]]);
  assert.equal(has(r,'h-native-program-evidence')?.rule.tier,'orange');
});
test('mentioning a program or loading a DLL does not mean launching the program',async()=>{
  const r=await scan('assets/helper.exe',pe(false),[['src/Render.java',Buffer.from('class Render { String s="helper.exe"; void f(){ System.load("renderer.dll"); } }')]]);
  assert.equal(has(r,'h-bundled-native-program')?.rule.tier,'amber');
    assert.ok(!has(r,'h-raw-ioc'), 'declared ZIP entry must not also be flagged as raw smuggling');
  assert.ok(!has(r,'h-native-program-evidence'));
});
test('program with independently identified packing sections flags above Review',async()=>{
  const b=pe(false); b.writeUInt16LE(2,70); b.write('UPX0',328); b.write('UPX1',368);
  assert.equal(has(await scan('assets/helper.exe',b),'h-native-program-evidence')?.rule.tier,'orange');
});
test('code obfuscation elsewhere raises the EXE flag without a launch call',async()=>{
  const r=await scan('assets/helper.exe',pe(false),[['src/Other.java',Buffer.from('class Other { String stamp = "ALLATORI"; }')]]);
  assert.equal(has(r,'h-native-program-obfuscated')?.rule.tier,'orange');
  assert.ok(!has(r,'h-native-program-evidence'));
});
test('obfuscation does not invent an EXE finding if no program is present',async()=>{
  const r=await scan('assets/renderer.dll',pe(true),[['src/Other.java',Buffer.from('class Other { String stamp = "ALLATORI"; }')]]);
  assert.ok(!has(r,'h-native-program-obfuscated'));
});

test('API names in a Windows library are capability only; concealment corroborates risk',async()=>{
  const b=pe(true);
  b.write('VirtualAllocEx\0WriteProcessMemory\0CreateRemoteThread\0',400);
  const present=await scan('assets/renderer.dll',b);
  assert.equal(has(present,'pe-inject')?.rule.tier,'amber');
  assert.notEqual(present.verdict.level,'red');
  const disguised=await scan('assets/preview.png',b);
  assert.equal(has(disguised,'pe-inject')?.rule.tier,'red');
});

test('explicitly non-executable memory is not fileless execution, but mixed use is still caught',async()=>{
  const base='void reserve(void){ VirtualAlloc(0,4096,MEM_COMMIT,PAGE_READWRITE); }';
  const safe=await scan('src/memory.c',Buffer.from(base));
  assert.ok(!has(safe,'fileless-mem'));
  const mixed=await scan('src/memory.c',Buffer.from(base+'\nvoid changed(void){ VirtualProtect(region,length,PAGE_EXECUTE_READ,&old); }'));
  assert.equal(has(mixed,'fileless-mem')?.rule.tier,'red');
});
