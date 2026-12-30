from rig import *
import subprocess
def cpu(pid):
    f=open('/proc/%d/stat'%pid).read().split(); return (int(f[13])+int(f[14]))/100
for sw in(.1,2,5):
    p=Pc('full2') if not os.path.exists('/tmp/pc/full2x') else None
    p.d='/tmp/pc/full'; p.mods=p.d+'/minecraft/mods'; p.dl=p.d+'/Downloads'; p.data=p.d+'/data'; p.cfg.update(ModFolders=[p.mods],DownloadFolders=[p.dl],SweepSeconds=sw)
    a=p.start(60,stay=True); time.sleep(5); c=cpu(a.pid); time.sleep(20); d=cpu(a.pid)-c; rss=int([l for l in open('/proc/%d/status'%a.pid) if 'VmRSS' in l][0].split()[1])//1024; a.kill(); a.communicate(); print('look every',sw,'s: %.2f%% of one core, %d MB'%(d/20*100,rss))
