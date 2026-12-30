import http.server,threading,json,os,shutil,subprocess,time,hashlib,zipfile,signal,sys,glob
ROOT='/home/claude/theseus'; TM='/home/claude/testmod/out'; MODS='./mods'
class Net:
    vt={}; mr={}; mode='ok'; calls=0; times=[]
class H(http.server.BaseHTTPRequestHandler):
    def log_message(s,*a):pass
    def out(s,c,o):
        b=json.dumps(o).encode(); s.send_response(c); s.send_header('Content-Length',str(len(b))); s.end_headers(); s.wfile.write(b)
    def do_GET(s):
        k=s.path.split('?')[0].split('/')[-1]
        if '/vt/' in s.path:
            Net.calls+=1; Net.times.append(time.time())
            if Net.mode=='down': return s.out(503,{})
            if Net.mode=='limit': return s.out(429,{})
            if s.headers.get('x-apikey')!='testkey' or Net.mode=='badkey': return s.out(401,{})
            v=Net.vt.get(k,(0,0)); 
            if v is None: return s.out(404,{})
            return s.out(200,{'data':{'attributes':{'last_analysis_stats':{'malicious':v[0],'suspicious':v[1],'undetected':60,'harmless':0}}}})
        if 'version_file' in s.path:
            v=Net.mr.get(k,(900,500000)); 
            return s.out(404,{}) if v is None else s.out(200,{'project_id':'%d_%d'%v})
        if 'project' in s.path:
            a,d=k.split('_'); return s.out(200,{'published':time.strftime('%Y-%m-%dT%H:%M:%SZ',time.gmtime(time.time()-int(a)*86400)),'downloads':int(d)})
srv=http.server.ThreadingHTTPServer(('127.0.0.1',0),H); threading.Thread(target=srv.serve_forever,daemon=True).start(); PORT=srv.server_port
sha=lambda p:hashlib.sha256(open(p,'rb').read()).hexdigest()
class Pc:
    def __init__(s,name,**kw):
        s.d='/tmp/pc/'+name; shutil.rmtree(s.d,ignore_errors=True); s.mods=s.d+'/minecraft/mods'; s.dl=s.d+'/Downloads'; s.data=s.d+'/data'
        for x in(s.mods,s.dl,s.data): os.makedirs(x)
        Net.vt={};Net.mr={};Net.mode='ok';Net.calls=0;Net.times=[]
        s.cfg=dict(ModFolders=[s.mods],DownloadFolders=[s.dl],Hold='full',VtUrl='http://127.0.0.1:%d/vt/'%PORT,MrUrl='http://127.0.0.1:%d/mr/'%PORT,VtKey='testkey',VtPerMinute=1000,SweepSeconds=.1,SettleSeconds=.3,RetrySeconds=1,Node=ROOT+'/nodes/n26/package/bin/node',Host=ROOT+'/host/host.cjs',Checker='/home/claude/src/mmc/minecraft-mod-malware-checker.html'); s.cfg.update(kw)
    def start(s,secs=60,die=None,stay=False,asd=False):
        json.dump(s.cfg,open(s.d+'/settings.json','w')); e=dict(os.environ); e.pop('JAVA_TOOL_OPTIONS',None)
        if die:e['THESEUS_DIE_AT']=die
        if stay:e['THESEUS_STAY']='1'
        if asd:e['THESEUS_AS_DESIGNED']='1'
        return subprocess.Popen(['mono',ROOT+'/bin/core.exe',s.data,s.d+'/settings.json',str(secs)],stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,env=e)
    def run(s,secs=60,**k): p=s.start(secs,**k); return p.communicate()[0]
    def put(s,src,name=None,where=None): t=(where or s.mods)+'/'+(name or os.path.basename(src)); shutil.copyfile(src,t); return t
    def cmd(s,c): open(s.data+'/cmd.t','w').write(c); os.rename(s.data+'/cmd.t',s.data+'/cmd'); 
    def ls(s,w=None): return sorted(os.listdir(w or s.mods))
    def q(s): 
        try: return [(i['Name'],i['Stage']) for i in json.loads(open(s.data+'/quarantine/list.txt').read()[65:])['Items']]
        except FileNotFoundError: return []
def small(i=0): # one of the user's real, small, clean mods
    c=sorted(glob.glob(MODS+'/*.jar'),key=os.path.getsize); return c[i]
def pops(o): return [l.split('POPUP',1)[1] for l in o.splitlines() if 'POPUP' in l]
R=[]
def check(name,ok,note=''):
    R.append(ok); print(('PASS ' if ok else 'FAIL ')+name+(('  -> '+str(note)) if (note!='' and not ok) or note else ''),flush=True)
