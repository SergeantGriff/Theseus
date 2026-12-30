from maze import *
N=192
BRZ=[(84,48,20),(128,76,30),(172,108,44),(208,144,66),(240,192,112),(255,230,170)]
CR=[(84,10,20),(128,18,28),(176,30,36),(214,54,48),(240,96,76)]
CAPE=[(58,8,22),(86,14,30),(118,22,38),(144,34,48)]
LIN=[(140,124,98),(182,166,134),(216,202,170),(238,228,204),(252,246,230)]
SK=[(110,66,42),(148,92,58),(184,122,80),(208,148,102)]
LEA=[(54,32,20),(84,52,32),(116,74,46),(146,98,62)]
def hero(sh,seed=11):
    R=random.Random(seed); im=Image.new('RGBA',(N,N),(0,0,0,0)); px=im.load()
    def put(x,y,c):
        if 0<=x<N and 0<=y<N: px[x,y]=tuple(c)+(255,)
    def box(x,y,w,h,P,base=2,u=2,side=0):
        # chunky block: lit top/left, dark right/bottom, 2px texture
        n=len(P)-1
        for j in range(0,h):
            for i in range(0,w):
                k=base
                if j<u or i<u:k=base+1
                if i>=w-u or j>=h-u:k=base-1
                put(x+i,y+j,P[max(0,min(n,k))])
        for j in range(u,h-u,2):
            for i in range(u,w-u,2):
                if R.random()<.16:
                    c=P[max(0,min(n,base+R.choice((-1,1))))]
                    for a in(0,1):
                        for b in(0,1):
                            if i+a<w-u and j+b<h-u: put(x+i+a,y+j+b,c)
    cx=96
    # cape: stepped blocks behind
    for k,(w,y) in enumerate(((92,70),(100,86),(108,102),(114,118),(118,134),(112,150))): box(cx-w//2,y,w,18,CAPE,2-(k%2 and 0),2)
    for x in(44,56,68,122,134,146): 
        for y in range(94,166): put(x,y,CAPE[0]);put(x+1,y,CAPE[1])
    # legs, greaves, sandals
    for s in(-1,1):
        lx=cx-26 if s<0 else cx+8
        box(lx,140,18,14,SK,2); box(lx-1,152,20,24,BRZ,2); 
        for y in range(156,172): put(lx+8,y,BRZ[4]);put(lx+9,y,BRZ[4])
        box(lx-3,175,24,9,LEA,2); 
        for i in(2,10,18): 
            for y in(175,176,177): put(lx-3+i,y,LEA[3]);put(lx-2+i,y,LEA[3])
    # tunic + skirt strips
    box(cx-32,72,64,62,LIN,2)
    for i in range(6): box(cx-33+i*11,128,11,20,LEA if i%2 else LIN,2); 
    for i in range(6): box(cx-33+i*11,144,11,4,BRZ,3,1)
    # arms
    for s in(-1,1):
        ax=cx-50 if s<0 else cx+32
        box(ax,86,18,22,SK,2); box(ax-1 if s<0 else ax+1,104,18,20,BRZ,2)
        box(ax-4 if s<0 else ax,68,22,20,BRZ,3)
        for y in(74,80):
            for x in range(3,19): put((ax-4 if s<0 else ax)+x,y,BRZ[1])
    # helmet
    hx,hy,hw,hh=cx-29,22,58,52
    box(hx,hy,hw,hh,BRZ,3,3)
    box(hx-3,hy+15,hw+6,7,BRZ,4,2)                 # brow band
    for i in range(6,hw,9): 
        for a in(0,1):
            for b in(0,1): put(hx+i+a,hy+18+b,BRZ[1])
    dark=(22,14,16)
    for y in range(hy+26,hy+35):                   # eye slots
        for x in range(hx+8,hx+hw-8):
            if not(cx-5<=x<cx+5): put(x,y,dark)
    for y in range(hy+35,hy+hh):                   # mouth opening
        for x in range(cx-7,cx+7): put(x,y,dark)
    for y in range(hy+22,hy+42):                   # nose guard
        for x in range(cx-4,cx+4): put(x,y,BRZ[4] if x<cx-1 else BRZ[2] if x>cx+1 else BRZ[3])
    for ex in(cx-17,cx+11):                        # thread-gold eyes
        for y in range(hy+28,hy+33):
            for x in range(ex,ex+6): put(x,y,G[4] if y<hy+30 else G[3])
    for x in range(hx+3,hx+hw-3):                  # engraved line
        if (x//3)%2==0: put(x,hy+10,BRZ[1]);put(x,hy+11,BRZ[1])
    # crest: stepped red blocks fanned over the helmet
    for i,h in enumerate((12,16,19,21,22,22,21,19,16,12)):
        box(cx-30+i*6,hy-h+4,6,h,CR,2+(i%2),1)
    box(cx-22,hy-1,44,5,BRZ,4,1)
    # shield, then hands on its edge
    sx,sy=cx-48,78
    shadow=Image.new('RGBA',(N,N),(0,0,0,0)); a=sh.getchannel('A').point(lambda v:110 if v else 0)
    t=Image.new('RGBA',sh.size,(10,6,10,255)); t.putalpha(a); shadow.paste(t,(sx+3,sy+4),t)
    shadow.putalpha(Image.composite(shadow.getchannel('A'),Image.new('L',(N,N),0),im.getchannel('A')))
    im.alpha_composite(shadow); im.alpha_composite(sh,(sx,sy)); px=im.load()
    for s in(-1,1):
        fx=sx-7 if s<0 else sx+89
        box(fx,102,14,20,SK,2,2)
        for k in(1,2,3):
            for i in range(6): put((fx+8+i if s<0 else fx+i),102+k*5,SK[0])
        for y in range(101,123):
            put(fx+14 if s<0 else fx-1,y,OUT)
        for i in range(6): put((fx+8+i if s<0 else fx+i),101,OUT);put((fx+8+i if s<0 else fx+i),122,OUT)
    # outline
    M={(x,y) for x in range(N) for y in range(N) if px[x,y][3]>0}
    for x in range(N):
        for y in range(N):
            if (x,y) not in M and any((x+i,y+j) in M for i,j in((1,0),(-1,0),(0,1),(0,-1))): put(x,y,OUT)
    return im
S=build(96,1,5,4,5,9,1,30,21,3)
if __name__=='__main__':
    H=hero(S); H.save('hero_native.png')
    sh=Image.new('RGBA',(1560,960),(236,236,240,255)); ImageDraw.Draw(sh).rectangle([960,0,1560,960],fill=(28,28,32,255))
    sh.alpha_composite(big(H,960),(0,0)); sh.alpha_composite(big(H,576),(970,10)); sh.alpha_composite(H,(980,640)); sh.alpha_composite(H.resize((96,96),Image.LANCZOS),(1200,640)); sh.save('hero.png')
