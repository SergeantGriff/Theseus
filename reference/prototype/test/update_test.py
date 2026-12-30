import sys; sys.path.insert(0,'/home/claude/theseus/test')
from rig import *
import updater as U, http.server
FILES={}
class D(http.server.BaseHTTPRequestHandler):
    def log_message(s,*a):pass
    def do_GET(s):
        b,mode=FILES[s.path]; s.send_response(200); s.send_header('Content-Length',str(len(b))); s.end_headers()
        s.wfile.write(b[:len(b)//2] if mode=='cut' else b)
ds=http.server.ThreadingHTTPServer(('127.0.0.1',0),D); threading.Thread(target=ds.serve_forever,daemon=True).start()
def remake(src,out,fn,extra=None):
    zi=zipfile.ZipFile(src)
    with zipfile.ZipFile(out,'w',zipfile.ZIP_DEFLATED) as zo:
        for i in zi.infolist():
            if i.filename!='fabric.mod.json': zo.writestr(i,zi.read(i))
        zo.writestr('fabric.mod.json',json.dumps(fn()))
def scan(p,w='/tmp/pc/scan'):
    x=Pc('scan'); t=x.put(p); 
    pr=x.start(2,stay=True); pr.communicate()              # empty-ish first look
    x=Pc('scan'); pr=x.start(60,stay=True); time.sleep(2); x.put(p); n=os.path.basename(p); r='no answer'; t0=time.time(); held=False
    while time.time()-t0<50:
        l=x.ls(); held|=n+'.disabled' in l
        if x.q(): r='dangerous, quarantined'; break
        if held and n in l: r='clean'; break
        time.sleep(.1)
    pr.kill(); pr.communicate(); return r
T='/tmp/upd'; shutil.rmtree(T,ignore_errors=True); os.makedirs(T)
FAB=[f for f in sorted(glob.glob(MODS+'/*.jar'),key=os.path.getsize) if 'fabric.mod.json' in zipfile.ZipFile(f).namelist()]; OLD=FAB[1]; meta=json.loads(zipfile.ZipFile(OLD).read('fabric.mod.json'),strict=False)
NEW=T+'/example-new.jar'; remake(OLD,NEW,lambda:{**meta,'version':'9.9.9'})
BAD=T+'/example-bad.jar'; remake(TM+'/prefire.jar',BAD,lambda:{**{k:v for k,v in (json.loads(zipfile.ZipFile(TM+'/prefire.jar').read('fabric.mod.json')) if 'fabric.mod.json' in zipfile.ZipFile(TM+'/prefire.jar').namelist() else {}).items()},'id':meta['id'],'version':'9.9.9'})
def fresh(n):
    d=T+'/'+n; shutil.rmtree(d,ignore_errors=True); os.makedirs(d+'/mods'); o=d+'/mods/'+os.path.basename(OLD); shutil.copyfile(OLD,o); return d,o
def info(p,name='example-9.9.9.jar',mode='ok',sha=None):
    b=open(p,'rb').read(); FILES['/'+name]=(b,mode); return {'files':[{'filename':name,'url':'http://127.0.0.1:%d/%s'%(ds.server_port,name),'size':len(b),'hashes':{'sha512':sha or hashlib.sha512(b).hexdigest()}}]}
act=lambda d:sorted(x for x in os.listdir(d+'/mods') if x.endswith('.jar'))
oldsha=U.h(OLD); newsha=U.h(NEW); no=lambda:False; ok=lambda p:'clean'
def same(d,o): return act(d)==[os.path.basename(OLD)] and U.h(o)==oldsha
d,o=fresh('good'); t=time.time(); r=U.update(d,o,info(NEW),scan,no)
check('good update, scanned by the real Theseus core',r=='updated' and act(d)==['example-9.9.9.jar'] and U.h(d+'/mods/example-9.9.9.jar')==newsha,(r,act(d),'%.0fs'%(time.time()-t)))
check('old version saved, byte for byte',U.h(d+'/backups/'+os.path.basename(OLD))==oldsha); check('no leftovers in mods folder',len(os.listdir(d+'/mods'))==1,os.listdir(d+'/mods'))
d,o=fresh('samename'); r=U.update(d,o,info(NEW,os.path.basename(OLD)),ok,no); check('new version with the same file name',r=='updated' and len(os.listdir(d+'/mods'))==1 and U.h(o)==newsha and U.h(d+'/backups/'+os.path.basename(OLD))==oldsha,r)
d,o=fresh('bad'); r=U.update(d,o,info(BAD),scan,no); check('update that turned malicious is refused, old kept',r.startswith('stopped: dangerous') and same(d,o),r)
for n,i in [('cut-off download',info(NEW,'a.jar','cut')),('tampered download',info(NEW,'b.jar',sha='0'*128)),('a different mod',info(FAB[2],'c.jar')),('sneaky file name',info(NEW,'../evil.jar'))]:
    d,o=fresh('x'); r=U.update(d,o,i,ok,no); check(n+' is refused, old kept',r.startswith('stopped') and same(d,o),r)
d,o=fresh('play'); P=[True]; r=U.update(d,o,info(NEW),ok,lambda:P[0]); a=r.startswith('waiting') and same(d,o); P[0]=False; r2=U.finish(d,no); check('waits while Minecraft is open, then finishes',a and r2=='updated' and act(d)==['example-9.9.9.jar'],(r,r2))
d,o=fresh('chg'); U.update(d,o,info(NEW),ok,lambda:True); open(o,'ab').write(b'x'); r=U.finish(d,no); check('you changed the mod meanwhile: it is left alone',r.startswith('stopped') and act(d)==[os.path.basename(OLD)],r)
for name in ['example-9.9.9.jar',os.path.basename(OLD)]:
  for at in ['downloading','scanned','ready','backup-half','backed-up','new-copied','old-off','new-on','cleaned']:
    d,o=fresh('kill'); i=info(NEW,name); pid=os.fork()
    if pid==0: os.environ['DIE']=at; U.update(d,o,i,ok,no); os._exit(0)
    code=os.waitstatus_to_exitcode(os.waitpid(pid,0)[1]); mid=act(d); r=U.finish(d,no); a=act(d)
    good=code==77 and len(mid)<=1 and len(a)==1 and len(os.listdir(d+'/mods'))==1 and U.h(d+'/mods/'+a[0])==(oldsha if at in('downloading','scanned') else newsha) and (at in('downloading','scanned') or U.h(d+'/backups/'+os.path.basename(OLD))==oldsha)
    check('killed at "%s"%s'%(at,' (same name)' if name!='example-9.9.9.jar' else ''),good,(code,mid,r,a))
print(sum(R),'of',len(R))
