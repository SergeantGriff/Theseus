// Runs the mod checker (borrowed/mod-checker, MIT, by Eyad) on one file and prints one line of JSON.
// It starts with almost no rights: see Theseus.Core/Opening. The checker's own file is used exactly as its author wrote it.
'use strict';
const fs=require('fs'),vm=require('vm');
const [,,html,jar]=process.argv;
const say=o=>{fs.writeSync(1,JSON.stringify(o)+'\n');};
process.on('uncaughtException',e=>{say({ok:false,error:String(e&&e.message||e).slice(0,300)});process.exit(3);});
process.on('unhandledRejection',e=>{say({ok:false,error:String(e&&e.message||e).slice(0,300)});process.exit(3);});
const page=fs.readFileSync(html,'utf8');
const a=page.indexOf('<script>',page.indexOf('</script>'))+8,b=page.lastIndexOf('</script>');
if(a<8||b<=a)throw new Error('checker layout changed');
const el={addEventListener(){},querySelectorAll(){return[]},querySelector(){return el},classList:{add(){},remove(){},toggle(){}},setAttribute(){},style:{},dataset:{}};
el.parentElement=el;
const doc=Object.assign(Object.create(el),{documentElement:el,body:el,querySelector(){return el},querySelectorAll(){return[]},addEventListener(){}});
// no fetch, no require, no process inside: the checker only gets what it needs to read bytes
const box={URL,URLSearchParams,AbortController,console:{log(){},warn(){},error(){},info(){},debug(){}},document:doc,
 atob,btoa,TextDecoder,TextEncoder,Blob,Response,DecompressionStream,crypto,performance,setTimeout,clearTimeout,requestAnimationFrame:setImmediate};
box.window=Object.assign(Object.create(el),{Blob,Response,DecompressionStream,TextDecoder,atob});
(async()=>{
 const analyze=vm.runInNewContext(page.slice(a,b)+'\n;analyze',box,{filename:'checker'});
 if(typeof analyze!=='function')throw new Error('checker has no analyze()');
 const bytes=fs.readFileSync(jar);
 const r=await analyze(new File([bytes],require('path').basename(jar)),()=>{});
 const v=r&&r.verdict; if(!v||typeof v.level!=='string'||typeof v.score!=='number')throw new Error('checker gave no verdict');
 // what it found, for the Details in a notification
 const found=(r.findings||[]).filter(f=>f&&f.rule&&!f.rule.inert&&f.rule.tier!=='info'&&!f.contextual).slice(0,12)
  .map(f=>({id:String(f.rule.id||'').slice(0,80),tier:String(f.rule.tier||''),name:String(f.rule.name||'').slice(0,160)}));
 say({ok:true,level:v.level,score:v.score,label:String(v.label||''),why:String(v.sub||'').slice(0,400),found,incomplete:!!v.incomplete,mb:Math.round(process.memoryUsage().rss/1048576)});
 process.exit(0);
})();
