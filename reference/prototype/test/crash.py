from rig import *
BAD=TM+'/prefire.jar'; bs=sha(BAD); GOOD=small(2); gs=sha(GOOD)
def have(p,h): 
    return [f for d in(p.mods,p.dl) for f in os.listdir(d) if sha(d+'/'+f)==h]
for pt in('q-noted','q-copied','q-proved','q-removed','save-written','save-swapped','h-noted','h-moved','h-released'):
    p=Pc('c_'+pt); p.put(small(0)); p.run()           # installed already
    bad= pt[0]=='q'
    p.put(BAD if bad else GOOD,'x.jar'); a=p.start(25,die=pt); a.communicate(); died=a.returncode!=0
    o=p.run(30)
    if bad: ok=have(p,bs)==[] and p.q()==[('x.jar','kept')] and len(glob.glob(p.data+'/quarantine/*.locked'))==1
    else: ok=have(p,gs)==['x.jar']
    check('power cut at '+pt,died and ok,'' if died and ok else (died,p.ls(),p.q(),[l for l in o.splitlines() if 'recover' in l or 'hold' in l]))
# many random kills with several files
import random
random.seed(5); lost=0; p=Pc('c_rand'); p.put(small(0)); p.run(); want={}
for i in range(1,9): want[sha(small(i))]=os.path.basename(small(i)); p.put(small(i))
p.put(BAD,'x.jar')
for k in range(25):
    a=p.start(60); time.sleep(random.uniform(.15,.9)); a.kill(); a.communicate()
o=p.run(60); left=[w for h,w in want.items() if have(p,h)!=[w]]
check('25 random power cuts, 8 good mods + 1 bad',left==[] and have(p,bs)==[] and [x for x in p.q() if x[1]=='kept']==[('x.jar','kept')],(left,p.q(),p.ls()) if left else '')
# damaged and tampered memory
f=p.data+'/memory.txt'; t=open(f).read(); open(f,'w').write(t[:len(t)//2]); o=p.run(10); check('half-written memory falls back to the backup','used backup' in o,'')
t=open(f).read(); open(f,'w').write(t.replace('"Trusted":false','"Trusted":true')); o=p.run(10); check('edited trusted list is thrown out','used backup' in o,'')
a=p.start(8,stay=True); time.sleep(2); s=p.start(3).communicate()[0]; a.kill(); check('second copy refuses to run','ALREADY RUNNING' in s,'')
