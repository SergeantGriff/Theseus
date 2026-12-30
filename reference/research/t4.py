import sys;sys.path.insert(0,'.')
from powers import *
# does any mod reach another mod's own code? and would reader->sender pairs be common?
M=sorted(glob.glob('./mods/*.jar'));own={};refs={};F={}
def classrefs(b):
  n=struct.unpack('>H',b[8:10])[0]
  r=cp(b);return {x.split('.')[0] for x in r[0]} if r else set()
for f in M:
  m=os.path.basename(f);z=zipfile.ZipFile(f);own[m]=set();refs[m]=set()
  for n in z.namelist():
    if n.endswith('.class'):own[m].add(n[:-6]);refs[m]|=classrefs(z.read(n))
  F[m]=set(k for k,v in feats(open(f,'rb').read())['powers'].items() if v)
who={}
for m,s in own.items():
  for c in s:who.setdefault(c,m)
sec={'login token','other apps folders','decrypt','screen or keys','clipboard'};out={'internet','start programs','load code'}
L=collections.Counter();pr=[]
for m in M:
  m=os.path.basename(m)
  for c in refs[m]-own[m]:
    if c in who and who[c]!=m:L[(m,who[c])]+=1
for (a,b),n in L.items():
  if (F[a]&sec and F[b]&out and not F[a]&out) or (F[b]&sec and F[a]&out and not F[b]&out):pr.append((a[:30],b[:30],n))
print('mods that use another mod:',len(L),'secret+send split pairs:',len(pr),pr)
# regex-style jSus patterns noise
P={'AppData':r'AppData','App Support':r'Application Support','cmd.exe':r'cmd\.exe','/bin/sh':r'/bin/sh','java -jar':r'java -jar','webhook':r'discord(app)?\.com/api(/v\d+)?/webhooks/\d+/','Login Data/Cookies':r'Default[/\\](Login Data|Local Storage|Web Data|Cookies|Network)|User Data[/\\](Local State|Default)','leveldb':r'Local Storage[/\\]leveldb'}
SQL=r"(?i)select\b.{0,80}\b(password_value|encrypted_value|credit_cards|origin_url|autofill)";P['browser db query']=SQL;P['filezilla']=r'(?i)filezilla|recentservers\.xml';P['linux/mac browsers']=r'(?i)(\.config|Application Support)[/\\](google-chrome|chromium|BraveSoftware|Microsoft[/\\ ]Edge|opera|vivaldi|Google[/\\]Chrome|Firefox)|\.mozilla[/\\]firefox|User Data[/\\]Default[/\\](Cookies|Web Data)'
hit=collections.defaultdict(set)
def go(d,m,dep=0):
  z=zipfile.ZipFile(io.BytesIO(d))
  for e in z.infolist():
    if e.filename.endswith('.class'):
      r=cp(z.read(e))
      for q in (r[1] if r else ()):
        for k,p in P.items():
          if re.search(p,q):hit[k].add(m)
    elif e.filename.endswith('.jar') and dep<4:
      try:go(z.read(e),m,dep+1)
      except Exception:pass
J=M+glob.glob('/home/claude/pairs/*/*.jar')
for f in J:go(open(f,'rb').read(),os.path.basename(f))
for k in P:print(k,len(hit[k]),sorted(hit[k])[:4])
IL=json.load(open('ioc/list.json'));IR=json.load(open('ioc/res.json'));G=[r for r in IR if r[2]=='green' and not r[0].startswith('mcam')]
n=sum(any(re.search(P[k],r[1]) for k in ('browser db query','filezilla','linux/mac browsers')) for r in G);print('jSus/jneedle green',len(G),'covered by 3 new general rules',n)
