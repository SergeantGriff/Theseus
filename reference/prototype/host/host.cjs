// Theseus mod-opener. Runs the mod checker on ONE file and prints one JSON line. Runs locked down (see Checker.cs).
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
 say({ok:true,level:v.level,score:v.score,label:String(v.label||''),why:String(v.sub||'').slice(0,400),incomplete:!!v.incomplete,mb:Math.round(process.memoryUsage().rss/1048576)});
 process.exit(0);
})();
