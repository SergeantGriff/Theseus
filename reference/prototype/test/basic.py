from rig import *
# existing install
p=Pc('basic'); p.put(small(0));p.put(small(1)); o=p.run(); print(o[-900:])
check('existing clean mods stay in place',len(p.ls())==2 and 'holding' not in o,p.ls())
# new clean mod
pr=p.start(40,stay=True); time.sleep(3); n=p.put(small(2)); seen=False
for _ in range(200):
    if any(x.endswith('.disabled') for x in p.ls()): seen=True
    if seen and not any(x.endswith('.disabled') for x in p.ls()): break
    time.sleep(.05)
check('new mod is held, then goes back by itself',seen and os.path.exists(n),p.ls())
b=p.put(TM+'/prefire.jar','CoolMod.jar'); time.sleep(6)
check('bad mod is quarantined',p.q()==[('CoolMod.jar','kept')] and not any('Cool' in x for x in p.ls()),(p.q(),p.ls()))
s=p.start(3).communicate()[0]; check('second copy refuses to run','ALREADY RUNNING' in s,s[:100])
pr.kill(); print(pr.communicate()[0][-1500:])
