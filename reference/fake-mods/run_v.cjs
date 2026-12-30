const fs=require('fs'),vm=require('vm');const [,,html,...jars]=process.argv;
const t=fs.readFileSync(html,'utf8');const src=t.slice(t.indexOf('<script>',t.indexOf('</script>'))+8,t.lastIndexOf('</script>'));
const d={addEventListener(){},querySelectorAll(){return[]},querySelector(){return this},classList:{add(){},remove(){},toggle(){}},setAttribute(){},style:{},dataset:{}};d.parentElement=d;Object.assign(d,{Blob,Response,DecompressionStream,TextDecoder,atob});
const dom={...d,documentElement:d,body:d};
const s={URL,URLSearchParams,AbortController,console,document:dom,window:d,atob,btoa,TextDecoder,TextEncoder,Blob,Response,DecompressionStream,crypto,performance,setTimeout,clearTimeout,requestAnimationFrame:setImmediate};
(async()=>{const an=vm.runInNewContext(src+'\n;analyze',s);let o=[];for(const j of jars){const r=await an(new File([fs.readFileSync(j)],j.split('/').pop()),()=>{});o.push(r.verdict.level+':'+r.verdict.score+':'+JSON.stringify(r.verdict.title||r.verdict.label||Object.values(r.verdict).filter(x=>typeof x==='string')))}console.log('OK',o.join(' '))})().catch(e=>console.log('FAIL',e.message.slice(0,120)));
