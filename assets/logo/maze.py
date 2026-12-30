from PIL import Image, ImageDraw
import random, math
TOP=[(120,125,134),(134,139,148),(148,153,162)]; HI=(198,203,211); FACE=(72,76,85); FACE2=(56,60,68)
RIM=[(150,155,164),(166,171,179),(182,187,195)]; RHI=(224,228,233); RLO=(92,97,106)
FLOOR=[(20,20,29),(27,27,38)]; OUT=(13,13,19)
G=[(140,76,10),(205,126,18),(250,186,40),(255,224,104),(255,248,200)]
RED=[(92,12,14),(158,24,26),(226,48,44),(255,110,96),(255,205,198)]
def halfw(t): return 1 if t<.5 else max(0,1-((t-.5)/.5)**1.9)
def mask(N,m):
    H=N-2*m; W=H/2; c=N/2; M=set()
    for y in range(m,N-m):
        w=max(1,halfw((y+.5-m)/H)*W)
        for x in range(N):
            if abs(x+.5-c)<=w and not((y-m)<max(1,N//40) and abs(x+.5-c)>w-max(1,N//40)): M.add((x,y))
    return M
def build(N,m,rim,wall,path,cols,chamber,want,ball,tw,gold=G,seeds=3000):
    M=mask(N,m); 
    out=[(x,y) for x in range(-1,N+1) for y in range(-1,N+1) if (x,y) not in M and any((x+i,y+j) in M for i in(-1,0,1) for j in(-1,0,1))]
    dist={p:min(math.hypot(p[0]-q[0],p[1]-q[1]) for q in out) for p in M}
    inner={p for p in M if dist[p]>rim+.3}
    P=wall+path; width=cols*path+(cols-1)*wall; x0=(N-width)//2; y0=min(p[1] for p in inner)
    def cell(c,r): return [(x0+c*P+i,y0+r*P+j) for i in range(path) for j in range(path)]
    C=set()
    for r in range(cols+4):
        for c in range(cols):
            if sum(p in inner for p in cell(c,r))>=.8*path*path: C.add((c,r))
    mid=cols//2; gr=max(1,round(max(r for c,r in C)*.40)); goal=(mid,gr); start=(mid,max(r for c,r in C if c==mid))
    ch={(mid+i,gr+j) for i in range(-chamber,chamber+1) for j in range(-chamber,chamber+1)}
    best=None
    for s in range(seeds):
        R=random.Random(s); par={start:None}; st=[start]; inn={start}; doors=[q for q in ((mid,gr-chamber-1),(mid-chamber-1,gr),(mid+chamber+1,gr)) if q in C]
        entry=None
        while st:
            c=st[-1]; n=[(c[0]+a,c[1]+b) for a,b in((1,0),(-1,0),(0,1),(0,-1))]
            n=[q for q in n if q in C and q not in par and q not in ch]
            if not n: st.pop(); continue
            q=R.choice(n); par[q]=c; st.append(q)
        for d in doors:
            if d not in par: continue
            pth=[d]
            while par[pth[-1]]: pth.append(par[pth[-1]])
            turns=sum(1 for i in range(1,len(pth)-1) if (pth[i+1][0]-pth[i][0],pth[i+1][1]-pth[i][1])!=(pth[i][0]-pth[i-1][0],pth[i][1]-pth[i-1][1]))
            sides=sum(1 for p in pth if p[0]<mid),sum(1 for p in pth if p[0]>mid)
            sc=-abs(len(pth)-want)-.8*abs(sides[0]-sides[1])+.15*turns+(3 if min(p[1] for p in pth)==0 else 0)
            if best is None or sc>best[0]: best=(sc,par,d,pth,s)
    sc,par,door,pth,s=best
    fl=set()
    def carve(a,b):
        ax,ay=x0+a[0]*P,y0+a[1]*P; bx,by=x0+b[0]*P,y0+b[1]*P
        for x in range(min(ax,bx),max(ax,bx)+path):
            for y in range(min(ay,by),max(ay,by)+path): fl.add((x,y))
    for q,p in par.items(): carve(q,p or q)
    for a in ch:
        for b in ch:
            if abs(a[0]-b[0])+abs(a[1]-b[1])==1: carve(a,b)
    inch=min(ch,key=lambda c:abs(c[0]-door[0])+abs(c[1]-door[1])); carve(door,inch)
    sx=x0+mid*P
    for y in range(y0+start[1]*P,N): # gateway at the point
        for x in range(sx,sx+path):
            if (x,y) in M: fl.add((x,y))
    fl&=M
    R=random.Random(7); im=Image.new('RGBA',(N,N),(0,0,0,0)); px=im.load()
    iswall=lambda p:p in M and p not in fl
    fh=max(1,wall//2) if N>=24 else 0
    for p in M:
        x,y=p
        if p in fl:
            f=0
            for k in range(1,fh+1):
                if iswall((x,y-k)): f=k;break
            col=(FACE if f==1 else FACE2) if f else FLOOR[1 if R.random()<.2 else 0]
        else:
            rm=dist[p]<=rim+.3
            pal=RIM if rm else TOP; col=R.choice(pal) if N>=48 else pal[1]
            if N>=96 and not rm:
                a=6; b=y//a
                if y%a==0 or (x+(a if b%2 else 0))%(2*a)==0: col=(108,113,122)
            up=(x,y-1);lf=(x-1,y)
            if not iswall(up) or not iswall(lf): col=RHI if rm else HI
            elif rm and N>=32 and (not iswall((x,y+1)) or not iswall((x+1,y))): col=RLO
            if N>=96 and rm and rim<dist[p]+1<=rim+1.3: col=RLO
        px[p]=col+(255,)
    # thread
    ctr=lambda c:(x0+c[0]*P+(path-tw)//2,y0+c[1]*P+(path-tw+(fh if path-tw>=fh+1 else 0))//2)
    pts=[(ctr(start)[0],N-1)]+[ctr(c) for c in pth[::-1]]+[ctr(inch),ctr(goal)]
    T=set()
    for a,b in zip(pts,pts[1:]):
        for x in range(min(a[0],b[0]),max(a[0],b[0])+tw):
            for y in range(min(a[1],b[1]),max(a[1],b[1])+tw): T.add((x,y))
    T&=M
    if N>=48:
        for p in fl-T:
            r=3 if N>=96 else 1
            dd=min([max(abs(i),abs(j)) for i in range(-r,r+1) for j in range(-r,r+1) if (p[0]+i,p[1]+j) in T] or [9])
            if dd<9:
                f=.36/dd; q=px[p]; px[p]=tuple(int(q[i]*(1-f)+gold[1][i]*f) for i in range(3))+(255,)
    for p in T:
        x,y=p; k=2
        if tw>1:
            if (x,y-1) not in T or (x-1,y) not in T:k=3
            elif (x,y+1) not in T or (x+1,y) not in T:k=1
        if tw>=3 and (x+y)%4==0:k=max(1,k-1)
        px[p]=gold[k]+(255,)
    # ball of thread
    gx=x0+goal[0]*P+path/2; gy=y0+goal[1]*P+path/2; r=ball/2
    for y in range(N):
        for x in range(N):
            dx,dy=x+.5-gx,y+.5-gy; q=math.hypot(dx,dy)
            if q<=r+(1 if N>=24 else 0):
                if q>r+.05: 
                    px[x,y]=gold[0]+(255,); continue
                k=2
                if dx+dy<-r*.55:k=3
                if dx+dy>r*.6:k=1
                if N>=48:
                    w=math.sin((dx*.9+dy*.55)*(1.15 if N>=96 else 1.6)) if dx-dy>0 else math.sin((dx*.45-dy*1.0)*(1.15 if N>=96 else 1.6))
                    if w>.55:k=max(0,k-1)
                    if w<-.7:k=min(4,k+1)
                elif N>=24 and (x-y)%3==0:k=max(1,k-1)
                if dx+dy<-r*1.05:k=4
                px[x,y]=gold[k]+(255,)
    if m:
        for x in range(N):
            for y in range(N):
                if (x,y) not in M and any((x+i,y+j) in M for i,j in((1,0),(-1,0),(0,1),(0,-1))): px[x,y]=OUT+(255,)
    print(N,'cells',len(C),'path',len(pth),'seed',s)
    return im
big=lambda im,n:im.resize((n,n),Image.NEAREST)
def allsizes(g=G):
    A={}
    A[128]=build(128,1,6,5,7,9,1,30,28,3,g)
    A[48]=build(48,1,3,2,4,7,0,17,10,2,g)
    A[32]=build(32,1,2,2,3,5,0,10,7,1,g)
    A[24]=build(24,0,2,1,3,5,0,10,6,1,g)
    A[20]=build(20,0,1,1,2,5,0,8,4,1,g)
    A[16]=build(16,0,1,1,2,5,0,8,4,1,g)
    return A
if __name__=='__main__':
    A=allsizes(); sh=Image.new('RGBA',(1400,900),(236,236,240,255)); ImageDraw.Draw(sh).rectangle([700,0,1400,900],fill=(28,28,32,255))
    for ox in(0,700):
        sh.alpha_composite(big(A[128],512),(ox+10,10)); y=10
        for n,z in((48,192-48),(32,128),(24,120),(16,112)): sh.alpha_composite(big(A[n],z),(ox+535,y)); y+=z+10
        x=ox+20
        for n in(16,20,24,32,48): sh.alpha_composite(A[n],(x,560)); x+=n+16
        sh.alpha_composite(big(A[128],256),(ox+20,630))
    sh.save('sheet2.png')
