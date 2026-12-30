from dna import *
F=sorted(glob.glob('./mods/*.jar'));M={f:jar(f,False) for f in F}
bad=t=use=0;ex=[]
for seed in range(4):
  random.seed(seed);G=F[:];random.shuffle(G);A,B=G[:44],G[44:]
  tr=collections.Counter(x for f in A for x in M[f])
  for x in A:
    E={q for q in M[x] if tr[q]==1}
    if len(E)<8:continue
    use+=1
    for y in B:
      t+=1
      if len(E&M[y])/len(E)>=.3:bad+=1;ex.append((os.path.basename(x),os.path.basename(y)))
print('mods usable as samples',use,'of 176; wrong matches',bad,'of',t,ex[:5])
