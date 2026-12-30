const {test}=require('node:test'),a=require('node:assert/strict');
const {RULES}=require('./scanner-harness.cjs')();
const rule=RULES.find(r=>r.id==='hwid');
const hit=s=>new RegExp(rule.pattern,rule.cs?'':'i').test(s);
test('fingerprint detector matches full method identifiers, not object, scheduler or description fragments',()=>{
 for(const s of ['CentralProcessor$ProcessorIdentifier','getProcessorIdentifier','?VirtualProcessorId@Context@Concurrency@@SAIXZ','getSerialNumberDescription','HidD_GetSerialNumberStringMetadata','_HidD_GetSerialNumberString@120'])a.equal(hit(s),false,s);
 for(const s of ['getSerialNumber()LString;','HidD_GetSerialNumberString','__imp_HidD_GetSerialNumberString','_HidD_GetSerialNumberString@12','__imp__HidD_GetSerialNumberString@12','getProcessorId()','ProcessorId: string','MachineGuid','/etc/machine-id','dmidecode'])a.equal(hit(s),true,s);
});
