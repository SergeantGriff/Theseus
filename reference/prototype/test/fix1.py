from rig import *
BAD=TM+'/prefire.jar'
def fresh(n,**k): p=Pc(n,**k); p.put(small(0)); p.run(); return p
p=fresh('relaunch'); Net.mode='down'; p.put(small(4),'a.jar'); a=p.start(60,stay=True); time.sleep(3); h1=p.ls(); p.put(small(4),'a.jar'); time.sleep(2); h2=p.ls(); a.kill(); lo=a.communicate()[0]
check('launcher re-adding a held mod is handled','a.jar' not in h2 and 'a.jar.disabled' in h2,(h1,h2,lo[-300:]))
big=max(glob.glob(MODS+'/*.jar'),key=os.path.getsize); print(big)
p=fresh('vanish'); p.put(big,'big.jar'); a=p.start(120,stay=True)
for _ in range(100):
    time.sleep(.1)
    if 'big.jar.disabled' in p.ls(): break
time.sleep(1); os.remove(p.mods+'/big.jar.disabled'); time.sleep(3); alive=a.poll() is None; a.kill(); o=a.communicate()[0]; print(alive,o[-900:])
# the hole: checker can't finish AND VirusTotal has never seen it
for asd in(True,False):
    p=fresh('hole%d'%asd); p.cfg['ScanSeconds']=0; Net.vt[sha(BAD)]=None; p.put(BAD,'x.jar'); a=p.start(10,stay=True,asd=asd); o=a.communicate()[0]; print('unreadable+unseen, as designed' if asd else 'unreadable+unseen, stricter',p.ls(),pops(o))
p=fresh('rate',VtPerMinute=4); Net.times=[]; [p.put(small(i)) for i in range(1,8)]
for k in range(3): a=p.start(90,stay=True); time.sleep(4); a.kill(); a.communicate()
check('limit survives restarts',len(Net.times)<=4,len(Net.times))
