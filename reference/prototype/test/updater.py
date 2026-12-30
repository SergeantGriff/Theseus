# test version of one-click update: download -> verify -> scan (real Theseus core) -> back up -> swap, resumable after a crash
import os,sys,json,hashlib,shutil,zipfile,urllib.request,time
h=lambda p:hashlib.sha512(open(p,'rb').read()).hexdigest()
def die(at):
    if os.environ.get('DIE')==at: os._exit(77)
def save(p,o):
    t=p+'.t'; f=open(t,'w'); json.dump(o,f); f.flush(); os.fsync(f.fileno()); f.close(); os.replace(t,p)
def modid(p):
    try: return json.loads(zipfile.ZipFile(p).read('fabric.mod.json'),strict=False)['id']
    except Exception: return None
def finish(d,playing):
    j=d+'/update.json'
    if not os.path.exists(j): return 'nothing'
    J=json.load(open(j)); old,new,st,bk=J['old'],J['new'],J['staged'],J['backup']; held=new+'.theseus-new.disabled'; gone=old+'.theseus-old.disabled'
    if J['step']=='ready':
        if playing(): return 'waiting for Minecraft to close'
        if os.path.exists(old) and h(old)!=J['oldsha'] and h(old)!=J['newsha']: os.remove(j); return 'stopped: your mod changed'
        if not(os.path.exists(bk) and h(bk)==J['oldsha']):
            os.makedirs(os.path.dirname(bk),exist_ok=True); shutil.copyfile(old,bk+'.t'); die('backup-half')
            if h(bk+'.t')!=J['oldsha']: return 'stopped: backup failed'
            os.replace(bk+'.t',bk)
        die('backed-up')
        if not os.path.exists(new) or old==new and h(old)==J['oldsha'] if os.path.exists(old) else not os.path.exists(new):
            if not(os.path.exists(held) and h(held)==J['newsha']): shutil.copyfile(st,held)
            die('new-copied')
            if h(held)!=J['newsha']: os.remove(held); return 'stopped: copy damaged'
            if os.path.exists(old): os.rename(old,gone)
            die('old-off'); os.rename(held,new)
        die('new-on')
        if old!=new and os.path.exists(old): os.rename(old,gone)
        if os.path.exists(gone): os.remove(gone)
        die('cleaned'); os.remove(j); shutil.rmtree(os.path.dirname(st),ignore_errors=True); return 'updated'
def update(d,old,info,scan,playing):
    f=info['files'][0]; name=f['filename']
    if os.path.basename(name)!=name or not name.endswith('.jar') or '\\' in name or ':' in name: return 'stopped: bad file name'
    s=d+'/staging'; shutil.rmtree(s,ignore_errors=True); os.makedirs(s); st=s+'/'+name
    try:
        with urllib.request.urlopen(f['url'],timeout=5) as r, open(st+'.part','wb') as o:
            n=0
            while True:
                b=r.read(65536)
                if not b:break
                n+=len(b); 
                if n>f['size']: return 'stopped: wrong size'
                o.write(b); die('downloading')
    except Exception as e: return 'stopped: download failed'
    if h(st+'.part')!=f['hashes']['sha512']: return 'stopped: fingerprint does not match Modrinth'
    os.rename(st+'.part',st)
    if modid(st)!=modid(old): return 'stopped: different mod'
    v=scan(st); die('scanned')
    if v!='clean': return 'stopped: '+v
    save(d+'/update.json',dict(step='ready',old=old,new=os.path.join(os.path.dirname(old),name),staged=st,backup=d+'/backups/'+os.path.basename(old),oldsha=h(old),newsha=h(st)))
    die('ready'); return finish(d,playing)
