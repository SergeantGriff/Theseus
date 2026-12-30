import sys;sys.path.insert(0,'.')
from powers import *
own=lambda F:set(k for k,v in F['powers'].items() if v)
# A real updates, own code only, versions in order
tot=0;g=[]
vk=lambda f:[int(x) for x in re.findall(r'\d+',os.path.basename(f)[4:])]
hostsnew=[]
for d in sorted(glob.glob('/home/claude/pairs/*/')):
  A=[(f,feats(open(f,'rb').read())) for f in sorted(glob.glob(d+'*.jar'))]
  for (f,a),(h,b) in zip(A,A[1:]):
    tot+=1;x=own(b)-own(a)
    if x:g.append((os.path.basename(h),x))
print('A own-code gains in real updates:',len(g),'of',tot,g)
# B plant red test jars in real mods
R=json.load(open('evres.json'));red=[x for x in R if x[2]=='red']
mods=sorted(glob.glob('./mods/*.jar'));Mo={os.path.basename(f):own(feats(open(f,'rb').read())) for f in mods}
Re={x[0]:own(feats(open(x[1],'rb').read())) if False else None for x in red}
E={x[0]:x[2] for x in json.load(open('ev.json'))}
c=n=0;per=[]
for m,p in Mo.items():
  k=sum(bool(set(E[r[0]])-p) for r in red);c+=k;n+=len(red);per.append((k/len(red),m,sorted(p)))
print('B planted:',c,'of',n,round(100*c/n,1),'%');per.sort();print('weakest',per[:12]);
print('mods with no powers at all in own code:',sum(not p for p in Mo.values()),'of',len(Mo))
# C borrowed strings false alarms on every real jar
IL=json.load(open('ioc/list.json'));IR={r[1]:r[2] for r in json.load(open('ioc/res.json'))}
S={x[2]:x[0] for x in IL}
hit=collections.defaultdict(set)
def strs(data,dep=0):
  o=set();z=zipfile.ZipFile(io.BytesIO(data))
  for e in z.infolist():
    if e.filename.endswith('.class') and e.file_size<8e6:
      r=cp(z.read(e))
      if r:o|=r[1]
    elif e.filename.endswith('.jar') and dep<4:
      try:o|=strs(z.read(e),dep+1)
      except Exception:pass
  return o
J=mods+glob.glob('/home/claude/pairs/*/*.jar')
for f in J:
  for q in strs(open(f,'rb').read()):
    if q in S:hit[q].add(os.path.basename(f))
fa=collections.Counter(S[q] for q in hit);print('C jars',len(J),'false-alarm strings by source',fa)
print({q:len(v) for q,v in hit.items() if not S[q].startswith('mcam')});print('mcam',{q[:30]:len(v) for q,v in list(hit.items()) if S[q].startswith('mcam')})
