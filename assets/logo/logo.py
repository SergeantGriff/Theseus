from PIL import Image
import random, math
STONE=[(74,78,86),(98,103,112),(122,127,136),(148,153,161),(176,181,188),(206,210,215)]
FLOOR=[(24,24,33),(31,31,42),(39,39,52)]
GOLD=[(150,84,14),(214,138,24),(250,190,46),(255,226,110),(255,248,196)]
OUT=(17,17,24)
def mask(N,m):
    # heater shield: flat top with small corner cuts, straight sides, curved point
    M=set(); top=m; bot=N-m; H=bot-top; W=(N-2*m)/2; c=N/2
    for y in range(top,bot):
        t=(y+.5-top)/H
        w=W if t<.42 else W*(1-((t-.42)/.58)**1.75)
        if y-top<max(1,N//32): w-=max(1,N//32)
        w=max(w,1)
        for x in range(N):
            if abs(x+.5-c)<=w: M.add((x,y))
    return M
def depth(M):
    # even thickness on straight and slanted edges
    N=max(max(p) for p in M)+3
    edge=[(x,y) for x in range(-1,N) for y in range(-1,N) if (x,y) not in M and any((x+i,y+j) in M for i in(-1,0,1) for j in(-1,0,1))]
    d={p:int(min(math.hypot(p[0]-q[0],p[1]-q[1]) for q in edge)-1+.35) for p in M}
    return d,max(d.values())+1
def draw(N,m,bands,tw,gem,seed=4,glow=True,brick=0):
    """bands: list of (kind,thickness) from the edge inward; kind W wall / C corridor"""
    rnd=random.Random(seed); M=mask(N,m); d,K=depth(M); c=N/2
    kind={};mid=[];a=0;walls=[]
    for k,t in bands:
        for i in range(t): kind[a+i]=(k,i,t)
        if k=='C': mid.append((a+(t-tw)//2,a+(t-tw)//2+tw-1))
        else: walls.append((a,a+t-1))
        a+=t
    ys=[p[1] for p in M]; 
    # chamber centre
    deep=[p for p in M if d[p]>=K-1]; gy=sum(p[1] for p in deep)/len(deep)+.5
    cy=round(gy)
    thread=set(); hw=tw/2
    incol=lambda x:abs(x+.5-c)<=hw
    for p in M:
        x,y=p
        for i,(lo,hi) in enumerate(mid[:-1]):
            if lo<=d[p]<=hi and ((x+.5<c+hw) if i%2==0 else (x+.5>c-hw)): thread.add(p)
    # connectors: bottom, top, bottom ... through each wall
    n=len(walls)
    for i in range(n):
        bottom=(i%2==0)
        lo=0 if i==0 else mid[i-1][0]; hi=mid[i][1] if i<len(mid)-1 else 999
        for p in M:
            x,y=p
            if incol(x) and ((y>=cy) if bottom else (y<cy)) and lo<=d[p]<=hi: thread.add(p)
    img=Image.new('RGBA',(N,N),(0,0,0,0)); px=img.load()
    gap=lambda x:abs(x+.5-c)<=hw+max(1,tw//2)
    isw={}
    for p in M:
        k=kind.get(d[p],('C',0,1)); w=k[0]=='W'
        if w:
            i=[j for j,(l,h) in enumerate(walls) if l<=d[p]<=h][0]
            if gap(p[0]) and ((p[1]>=cy) if i%2==0 else (p[1]<cy)): w=False
        isw[p]=w
    for p in M:
        x,y=p
        if isw[p]:
            up=isw.get((x,y-1),False); lf=isw.get((x-1,y),False); dn=isw.get((x,y+1),False); rt=isw.get((x+1,y),False)
            s=2+rnd.choice([0,0,0,1,-1] if N>16 else [0])
            if not up or not lf: s=4+(1 if (not up and not lf) else 0)
            elif not dn or not rt: s=1
            if brick and up and dn:
                b=(y//brick); off=(brick if b%2 else 0)
                if y%brick==0 or (x+off)%(brick*2)==0: s=max(0,s-1)
            px[x,y]=STONE[max(0,min(5,s))]+(255,)
        else:
            s=1 if rnd.random()<.8 else 2
            if isw.get((x,y-1),False) or isw.get((x-1,y),False): s=0
            px[x,y]=FLOOR[s]+(255,)
    if glow:
        for p in M:
            if p in thread or isw[p]: continue
            r=2 if N>=64 else 1
            m2=min([max(abs(i),abs(j)) for i in range(-r,r+1) for j in range(-r,r+1) if (p[0]+i,p[1]+j) in thread] or [9])
            if m2<9:
                f=.34/m2; q=px[p]; px[p]=tuple(int(q[i]*(1-f)+GOLD[1][i]*f) for i in range(3))+(255,)
    for p in thread:
        x,y=p
        s=2
        if tw>1:
            if (x,y-1) not in thread or (x-1,y) not in thread: s=3
            if (x,y+1) not in thread or (x+1,y) not in thread: s=1 if s!=3 else 2
        px[p]=GOLD[s]+(255,)
    # gold block at the centre
    g=gem; x0=int(c-g/2); y0=cy-g//2
    for y in range(-1,g+1):
        for x in range(-1,g+1):
            e=x in(-1,g) or y in(-1,g)
            if e:
                if N>16 and not((x in(-1,g)) and (y in(-1,g))): px[x0+x,y0+y]=GOLD[0]+(255,)
                continue
            s=2
            if y==0 or x==0: s=3
            if y==g-1 or x==g-1: s=1
            if (x,y)==(0,0) or (g>=6 and x<=1 and y<=1): s=4
            if g>=8 and x==y and 1<x<g-2: s=3
            px[x0+x,y0+y]=GOLD[s]+(255,)
    # dark outline outside the shield
    for x in range(N):
        for y in range(N):
            if (x,y) not in M and any((x+i,y+j) in M for i,j in((1,0),(-1,0),(0,1),(0,-1))): px[x,y]=OUT+(255,)
    return img
big=lambda im,n:im.resize((n,n),Image.NEAREST)
A16=draw(16,0,[('W',1),('C',2),('W',1),('C',9)],2,2,glow=False)
A24=draw(24,0,[('W',2),('C',3),('W',2),('C',9)],2,4,glow=False)
A32=draw(32,1,[('W',2),('C',4),('W',2),('C',9)],2,4)
A64=draw(64,2,[('W',4),('C',4),('W',3),('C',4),('W',3),('C',30)],2,8,brick=4)
A20=draw(20,0,[('W',2),('C',2),('W',1),('C',9)],2,4,glow=False)
A48=big(A24,48)
fr={16:A16,20:A20,24:A24,32:A32,40:big(A20,40),48:A48,64:big(A32,64),128:big(A32,128),256:big(A64,256)}
if __name__=='__main__':
    sh=Image.new('RGBA',(1330,520),(236,236,240,255))
    from PIL import ImageDraw; ImageDraw.Draw(sh).rectangle([665,0,1330,520],fill=(28,28,32,255))
    for ox in(0,665):
        x=ox+8
        for im,n in((A16,128),(A24,144),(A32,160)):
            sh.alpha_composite(big(im,n),(x,8)); x+=n+8
        x=ox+8
        for n in(16,20,24,32,48,64): sh.alpha_composite(fr[n],(x,190)); x+=n+10
        sh.alpha_composite(big(A64,256),(ox+300,190+60))
    sh.save('sheet.png')
