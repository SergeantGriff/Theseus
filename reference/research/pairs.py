from powers import *
G=collections.Counter();tot=0;ex=collections.defaultdict(list);hostn=0;natn=0;jarn=0;anyp=0
for d in sorted(glob.glob('/home/claude/pairs/*/')):
  L=sorted(glob.glob(d+'*.jar'));A=[]
  for f in L:
    try:A.append((f,flat(feats(open(f,'rb').read()))))
    except Exception as e:print('bad',f,e)
  for (f,a),(g,b) in zip(A,A[1:]):
    tot+=1;np=b[0]-a[0];nh=b[1]-a[1];nn=b[2]-a[2];nj=b[3]-a[3]
    if np:anyp+=1
    for p in np:G[p]+=1;ex[p].append((os.path.basename(g)))
    if nh:hostn+=1;ex['host'].append((os.path.basename(g),sorted(nh)[:4]))
    if nn:natn+=1;ex['nat'].append((os.path.basename(g),sorted(nn)[:4]))
    if nj:jarn+=1
print('pairs',tot,'any new power',anyp,'new host',hostn,'new native',natn,'new nested',jarn)
for k,v in G.most_common():print(k,v,ex[k][:8])
print(ex['host']);print(ex['nat'])
print('--- powers across the 87')
C=collections.Counter();n=0;combo=collections.Counter()
for f in glob.glob('./mods/*.jar'):
  a=flat(feats(open(f,'rb').read()));n+=1
  for p in a[0]:C[p]+=1
print(n,C.most_common())
