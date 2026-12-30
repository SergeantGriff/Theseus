const fs=require('fs');const t=fs.readFileSync('/tmp/run_min.cjs','utf8').replace("r.verdict.level+':'+r.verdict.score","r.verdict.level+':'+r.verdict.score+':'+JSON.stringify(r.verdict.title||r.verdict.label||Object.values(r.verdict).filter(x=>typeof x==='string'))");
fs.writeFileSync('run_v.cjs',t);
