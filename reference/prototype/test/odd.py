from rig import *
BAD=TM+'/prefire.jar'
def fresh(n,**k): p=Pc(n,**k); p.put(small(0)); p.run(); return p
def tail(o): return [l[24:150] for l in o.splitlines()][-6:]
# checker cannot finish
for asd in(True,False):
    p=fresh('choke%d'%asd,ScanSeconds=20,ScanMB=512); p.put('/tmp/choke.jar'); Net.vt[sha('/tmp/choke.jar')]=None; Net.mr={hashlib.sha1(open('/tmp/choke.jar','rb').read()).hexdigest():None}
    o=p.run(30,asd=asd); inn='choke.jar' in p.ls()
    print('  choke',('as designed' if asd else 'stricter'),'-> loads in Minecraft:',inn, [l[24:140] for l in o.splitlines() if 'checker' in l], pops(o))
p=fresh('garb'); p.put('/tmp/garbage.jar'); o=p.run(15); print('  garbage jar:',p.ls(),[l[24:160] for l in o.splitlines() if 'checker' in l])
p=fresh('noid'); p.put('/tmp/noid.jar'); o=p.run(15); check('jar with no mod ID in mods folder is still checked',p.q()!=[],p.q())
p=fresh('noid2'); p.put('/tmp/noid.jar',where=p.dl); o=p.run(6); check('same jar in Downloads is ignored as not a mod',p.q()==[] and 'noid.jar' in p.ls(p.dl))
# user's own disabled copy with the same name
p=fresh('clash'); p.put(small(3),'a.jar.disabled'); old=sha(p.mods+'/a.jar.disabled'); p.put(small(4),'a.jar'); o=p.run(20); check("user's own disabled mod survives a name clash",os.path.exists(p.mods+'/a.jar') and sha(p.mods+'/a.jar.disabled')==old,p.ls())
# launcher puts the held file back
p=fresh('relaunch',VtPerMinute=0); f=p.put(small(4),'a.jar'); a=p.start(60,stay=True); time.sleep(3); h1=p.ls(); p.put(small(4),'a.jar'); time.sleep(2); h2=p.ls(); a.kill(); lo=a.communicate()[0]
check('launcher re-adding a held mod is handled','a.jar' not in h2 and 'a.jar.disabled' in h2,(h1,h2))
# VirusTotal down, then Use them for now, then it comes back with bad news
p=fresh('down',DownMinutes=.05); Net.mode='down'; m=p.put(small(4),'a.jar'); a=p.start(90,stay=True); time.sleep(8); c1='a.jar.disabled' in p.ls(); p.cmd('usenow'); time.sleep(3); c2='a.jar' in p.ls(); Net.vt[sha(small(4))]=(9,0); Net.mode='ok'; time.sleep(6); a.kill(); o=a.communicate()[0]
check('VirusTotal down: held, let in by hand, later caught',c1 and c2 and p.q()==[('a.jar','kept')],(c1,c2,p.q(),pops(o)))
p=fresh('key'); Net.mode='badkey'; p.put(small(4),'a.jar'); a=p.start(60,stay=True); time.sleep(5); a.kill(); o=a.communicate()[0]; check('rejected key raises one alert',len([x for x in pops(o) if 'accept your key' in x])==1,pops(o))
# speed limit
p=fresh('rate',VtPerMinute=4); Net.times=[]; [p.put(small(i)) for i in range(1,7)]; a=p.start(90,stay=True); time.sleep(14); n=len(Net.times); a.kill(); a.communicate(); check('never more than 4 VirusTotal lookups a minute',n<=4,n)
a=p.start(90,stay=True); time.sleep(6); n2=len(Net.times); a.kill(); a.communicate(); print('  after a restart inside the same minute, total lookups:',n2)
# strictness, restore and trust, re-check
p=fresh('trust'); s4=sha(small(4)); Net.vt[s4]=(4,0); p.put(small(4),'a.jar'); o=p.run(20); check('4 engines -> quarantined',p.q()==[('a.jar','kept')])
a=p.start(90,stay=True); time.sleep(2); p.cmd('restore a.jar'); time.sleep(3); r1='a.jar' in p.ls() and p.q()==[]; p.cmd('recheck'); time.sleep(4); r2='a.jar' in p.ls(); Net.vt[s4]=(9,0); p.cmd('recheck'); time.sleep(4); r3=p.q()==[('a.jar','kept')]; a.kill(); o=a.communicate()[0]
check('restored+trusted stays through a re-check, caught when more engines flag it',r1 and r2 and r3,(r1,r2,r3,tail(o)))
Net.vt[s4]=(3,0); p=fresh('mild'); Net.vt[s4]=(3,0); p.put(small(4),'a.jar'); o=p.run(20); check('3 engines -> goes back in with a mild pop-up','a.jar' in p.ls() and 'Worth a look' in str(pops(o)),pops(o))
# file vanishes mid-scan; folder missing
big=max(glob.glob(MODS+'/*.jar'),key=os.path.getsize); p=fresh('vanish'); p.put(big,'big.jar'); a=p.start(120,stay=True); time.sleep(2.5); [os.remove(p.mods+'/'+x) for x in p.ls() if 'big' in x]; time.sleep(2); alive=a.poll() is None; a.kill(); o=a.communicate()[0]; check('mod taken away mid-scan: no crash',alive and 'removed by something else' in o,tail(o))
p=fresh('gone'); a=p.start(60,stay=True); time.sleep(1.5); shutil.move(p.mods,p.d+'/away'); time.sleep(1); shutil.move(p.d+'/away',p.mods); p.put(BAD); time.sleep(3); a.kill(); o=a.communicate()[0]; check('mods folder disappears and returns','folder is back' in o and p.q()!=[],tail(o))
# swap contents keeping size and date
p=fresh('swap'); f=p.put(small(4),'a.jar'); p.run(20); st=os.stat(f); b=bytearray(open(BAD,'rb').read()); b=bytes(b)+b'\0'*0; pad=st.st_size-len(b)
z=open(f,'wb'); z.write(b'\0'*pad+b); z.close(); os.utime(f,ns=(st.st_atime_ns,st.st_mtime_ns)); a=p.start(90,stay=True); time.sleep(3); s1=p.q(); p.cmd('recheck'); time.sleep(5); s2=p.q(); a.kill(); a.communicate(); print('  swapped contents, same size and date: caught by normal sweep:',s1!=[],' by re-check:',s2!=[])
# still downloading
p=fresh('slow'); d=open(small(5),'rb').read(); a=p.start(60,stay=True); f=open(p.mods+'/s.jar','wb'); 
for i in range(6): f.write(d[i*len(d)//6:(i+1)*len(d)//6]); f.flush(); time.sleep(.6)
f.close(); time.sleep(4); a.kill(); o=a.communicate()[0]; print('  stalling download, scans seen:',len([l for l in o.splitlines() if 'new file' in l]),p.ls())
print(sum(R),'of',len(R),'passed')
