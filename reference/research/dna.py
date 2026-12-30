import struct,zipfile,hashlib,io,glob,os,collections,json,random
LEN={}
for o in range(256):LEN[o]=1
for o in [0x10,0x12,0x15,0x16,0x17,0x18,0x19,0x36,0x37,0x38,0x39,0x3a,0xa9,0xbc]:LEN[o]=2
for o in [0x11,0x13,0x14,0x84,*range(0x99,0xa9),*range(0xb2,0xb9),0xbb,0xbd,0xc0,0xc1,0xc6,0xc7]:LEN[o]=3
LEN[0xc5]=4;LEN[0xb9]=LEN[0xba]=LEN[0xc8]=LEN[0xc9]=5
API=('java/','javax/','com/sun/','sun/','org/lwjgl')
def methods(b):
  U=lambda p:struct.unpack('>H',b[p:p+2])[0];n=U(8);p=10;C=[None]*n;i=1
  while i<n:
    t=b[p]
    if t==1:l=U(p+1);C[i]=b[p+3:p+3+l].decode('utf8','replace');p+=3+l
    elif t in(3,4,9,10,11,12,17,18):C[i]=(t,U(p+1),U(p+3));p+=5
    elif t in(5,6):p+=9;i+=1
    elif t in(7,8,16,19,20):C[i]=(t,U(p+1));p+=3
    elif t==15:p+=4
    else:return
    i+=1
  p+=6;k=U(p);p+=2+2*k
  def attrs(p):
    k=U(p);p+=2
    for _ in range(k):
      l=struct.unpack('>I',b[p+2:p+6])[0];yield C[U(p)],p+6,l;p+=6+l
    yield None,p,0
  k=U(p);p+=2
  for _ in range(k):
    for a,q,l in attrs(p+6):
      if a is None:p=q
  k=U(p);p+=2
  for _ in range(k):
    code=None
    for a,q,l in attrs(p+6):
      if a is None:p=q
      elif a=='Code':code=(q+8,struct.unpack('>I',b[q+4:q+8])[0])
    if not code:continue
    s,L=code;e=s+L;x=s;T=[]
    while x<e:
      o=b[x]
      if o==0xaa:y=x+1+(-(x+1-s)%4);lo,hi=struct.unpack('>ii',b[y+4:y+12]);z=y+12+4*(hi-lo+1)
      elif o==0xab:y=x+1+(-(x+1-s)%4);z=y+8+8*struct.unpack('>i',b[y+4:y+8])[0]
      elif o==0xc4:z=x+(6 if b[x+1]==0x84 else 4)
      else:z=x+LEN[o]
      t=str(o)
      if 0xb2<=o<=0xb9:
        r=C[U(x+1)]
        try:
          ow=C[C[r[1]][1]]
          if ow.startswith(API):t+=ow+'.'+C[C[r[2]][1]]
        except Exception:pass
      if not(0x15<=o<=0x2d or 0x36<=o<=0x4e):T.append(t)  # local-variable shuffling ignored
      x=z
    if len(T)>=25:yield hashlib.md5(' '.join(T).encode()).digest()[:8]
def jar(f,nest=True):
  S=set()
  def g(d,k=0):
    z=zipfile.ZipFile(io.BytesIO(d))
    for e in z.infolist():
      if e.filename.endswith('.class') and e.file_size<8e6:
        try:S.update(methods(z.read(e)))
        except Exception:pass
      elif nest and e.filename.endswith('.jar') and k<4:
        try:g(z.read(e),k+1)
        except Exception:pass
  g(open(f,'rb').read());return S
if __name__=='__main__':
  M={f:jar(f,False) for f in sorted(glob.glob('./mods/*.jar'))}
  sim=lambda a,b:len(a&b)/max(1,min(len(a),len(b)))
  K=[k for k in M if len(M[k])>=8];u=[(sim(M[a],M[b]),os.path.basename(a)[:28],os.path.basename(b)[:28]) for i,a in enumerate(K) for b in K[i+1:]];u.sort(reverse=True)
  print('unrelated pairs',len(u),'over 30%:',sum(x[0]>.3 for x in u),'over 10%:',sum(x[0]>.1 for x in u),u[:8])
  v=[];w=[]
  for d in glob.glob('/home/claude/pairs/*/'):
    L=[jar(f,False) for f in sorted(glob.glob(d+'*.jar'))];L=[x for x in L if len(x)>=8]
    v+=[sim(a,b) for a,b in zip(L,L[1:])]
    if len(L)>2:w.append(sim(L[0],L[-1]))
  v.sort();print('same mod, next version: n',len(v),'median',round(v[len(v)//2],2),'over 30%:',sum(x>.3 for x in v));w.sort();print('same mod, ~13 versions apart:',[round(x,2) for x in w])
  # malware samples: test jars not matching clean mods
  clean=set().union(*M.values())
  for f in glob.glob('/home/claude/testmod/out/*.jar'):s=jar(f);print(os.path.basename(f),len(s),'shared with clean mods',len(s&clean))
