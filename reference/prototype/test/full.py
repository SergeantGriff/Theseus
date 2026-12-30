from rig import *
p=Pc('full'); 
for f in glob.glob(MODS+'/*.jar'): p.put(f)
before={x:sha(p.mods+'/'+x) for x in p.ls()}
Net.vt={h:(0,0) for h in before.values()}
t=time.time(); a=p.start(570); o=a.communicate()[0]
ck=[l for l in o.splitlines() if ' checker ' in l]
from collections import Counter
print(Counter(l.split(' checker ')[1].split()[0] for l in ck)); print(o.splitlines()[-1])
sl=sorted(((float(l.split(' in ')[1].split('s:')[0]),l.split('s: ')[-1]) for l in ck),reverse=True); print(sl[:6]); print('under 2s',sum(x<2 for x,_ in sl))
check('all 87 untouched',{x:sha(p.mods+'/'+x) for x in p.ls()}==before)
print('popups',len(pops(o))); [print(' ',x) for x in pops(o)]
t=time.time(); o=p.run(20); print('restart with nothing new:',o.splitlines()[-1])
