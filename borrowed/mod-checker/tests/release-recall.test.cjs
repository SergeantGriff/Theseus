const {test}=require('node:test');
const assert=require('node:assert/strict');
const {analyze}=require('./scanner-harness.cjs')();

function zip(files){
  const local=[],central=[]; let offset=0;
  for(const [name,data] of files){
    const n=Buffer.from(name), b=Buffer.from(data), l=Buffer.alloc(30),c=Buffer.alloc(46);
    l.writeUInt32LE(0x04034b50); c.writeUInt32LE(0x02014b50);
    for(const p of [18,22])l.writeUInt32LE(b.length,p);
    for(const p of [20,24])c.writeUInt32LE(b.length,p);
    l.writeUInt16LE(n.length,26); c.writeUInt16LE(n.length,28); c.writeUInt32LE(offset,42);
    local.push(l,n,b);central.push(c,n);offset+=l.length+n.length+b.length;
  }
  const end=Buffer.alloc(22);end.writeUInt32LE(0x06054b50);
  end.writeUInt16LE(files.length,8);end.writeUInt16LE(files.length,10);
  end.writeUInt32LE(central.reduce((n,b)=>n+b.length,0),12);end.writeUInt32LE(offset,16);
  return Buffer.concat([...local,...central,end]);
}
const scan=(name,data)=>analyze(new File([zip([
  ['fabric.mod.json','{"schemaVersion":1,"id":"recall-fixture","version":"1.0"}'],[name,data]
])],'fixture.jar'),()=>{});
const finding=(r,id)=>r.findings.find(f=>f.rule.id===id);
const pool=(url)=>JSON.stringify({pools:[{url,algo:'rx/0'}]});
for(const addr of ['192.0.2.17:3333','[2001:db8::17]:3333','pool:3333','pool.example:3333']){
  test('structured mining settings retain the configuration finding',async()=>{
    assert.equal(finding(await scan('settings.json',pool(addr)),'miner-wallet-cfg')?.rule.tier,'orange');
  });
}
test('an invalid endpoint or unrelated identifier does not corroborate mining',async()=>{
  assert.ok(!finding(await scan('settings.json',pool('pool:65536')),'miner-wallet-cfg')?.rule.tier);
  assert.ok(!finding(await scan('settings.json',JSON.stringify({label:'RandomXOR',pools:[{url:'pool:3333'}],ui:{algo:'rx/0'}})),'miner-wallet-cfg'));
});
for(const [name,source] of [
  ['src/Fixture.cs','using System.Runtime.InteropServices; class Fixture { [DllImport("ntdll.dll")] private static extern int LdrLoadDll(); }'],
  ['src/Fixture.cs','using System.Runtime.InteropServices; class Fixture { object Inspect(System.IntPtr handle) => NativeLibrary.GetExport(handle, "MemoryLoadLibrary"); }'],
  ['src/Fixture.java','import com.sun.jna.NativeLibrary; class Fixture { Object f(NativeLibrary lib) { return lib.getFunction("MemoryLoadLibrary"); } }'],
  ['src/Fixture.h','void* MemoryModule(const void* data, unsigned long size);'],
]){
  test('an explicit native binding without execution evidence stays in Review',async()=>{
    assert.equal(finding(await scan(name,source),'dll-reflective')?.rule.tier,'amber');
  });
}
test('unrelated Java and C# names and commented bindings do not count',async()=>{
  for(const [name,src] of [
    ['src/Fixture.java','class Fixture { String MemoryModule; Object getFunction(String s){return s;} Object f(){return getFunction("MemoryLoadLibrary");} }'],
    ['src/Fixture.cs','class Fixture { string s="LdrLoadDll"; /* [DllImport("ntdll.dll")] public static extern int LdrLoadDll(); */ }'],
  ])assert.ok(!finding(await scan(name,src),'dll-reflective'));
});
function plist(key,value,wide){
  const str=(v,w=false)=>{
    let raw=Buffer.from(v,w?'utf16le':'ascii');if(w)raw=raw.swap16();
    return Buffer.concat([Buffer.from(v.length<15?[ (w?0x60:0x50)|v.length ]:[(w?0x60:0x50)|15,0x10,v.length]),raw]);
  };
  const nodes=[Buffer.from([0xd1,1,2]),str(key,wide),str(value,wide)];
  let p=8;const offs=nodes.map(n=>{const o=p;p+=n.length;return o;});
  const trailer=Buffer.alloc(32);trailer[6]=trailer[7]=1;trailer[15]=3;trailer[31]=p;
  return Buffer.concat([Buffer.from('bplist00'),...nodes,Buffer.from(offs),trailer]);
}
test('a credential-shaped placeholder in a binary settings field is reviewed without exposing the value',async()=>{
  const placeholder=['A'.repeat(24),'B'.repeat(6),'C'.repeat(27)].join('.');
  for(const wide of [false,true]){
    const hit=finding(await scan('settings.plist',plist('discord_token',placeholder,wide)),'cred-discord-plist');
    assert.equal(hit?.rule.tier,'amber');
    assert.ok(!JSON.stringify(hit).includes(placeholder));
  }
  for(const data of [plist('assetIdentifier',placeholder),plist('discord_token','inert'),plist('discord_token',placeholder).subarray(0,-5)]){
    assert.ok(!finding(await scan('settings.plist',data),'cred-discord-plist'));
  }
});
test('validated native metadata survives image-tail extraction; malformed headers do not gain native semantics', async()=>{
  const image=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j1foAAAAASUVORK5CYII=','base64');
  const b=Buffer.alloc(512);
  b.write('MZ');b.writeUInt32LE(64,60);b.write('PE\0\0',64);
  b.writeUInt16LE(0x8664,68);b.writeUInt16LE(1,70);b.writeUInt16LE(0xf0,84);
  b.writeUInt16LE(0x2022,86);b.writeUInt16LE(0x20b,88);
  // Header and labels only. This fixture contains no executable instructions.
  b.write('MemoryLoadLibrary\0VirtualAllocEx\0WriteProcessMemory\0CreateRemoteThread\0',380);
  const suspect=await scan('assets/sample.png',Buffer.concat([image,b]));
  for(const id of ['dll-reflective','fileless-mem','pe-inject'])assert.ok(finding(suspect,id),id);
  b.fill(0,64,68);
  const malformed=await scan('assets/sample.png',Buffer.concat([image,b]));
  assert.ok(!finding(malformed,'pe-inject'));
});
