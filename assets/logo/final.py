from maze import *
import struct,io
def small(g):
    A={128:build(128,1,6,5,7,9,1,30,28,3,g),48:build(48,1,3,2,4,7,0,17,10,2,g),32:build(32,1,2,2,3,5,0,10,7,1,g),24:build(24,0,2,2,3,3,0,6,6,1,g),20:build(20,0,1,2,3,3,0,6,6,1,g),16:build(16,0,1,1,3,3,0,6,5,1,g)}
    return A,{16:A[16],20:A[20],24:A[24],32:A[32],40:big(A[20],40),48:A[48],64:big(A[32],64),128:A[128],256:big(A[128],256)}
def ico(fr,path):
    items=[]
    for n in sorted(fr):
        im=fr[n]
        if n==256:
            b=io.BytesIO(); im.save(b,'PNG'); items.append((n,b.getvalue())); continue
        px=im.tobytes('raw','BGRA'); rows=[px[i*n*4:(i+1)*n*4] for i in range(n)][::-1]; al=im.getchannel('A').tobytes(); st=((n+31)//32)*4; mk=b''
        for y in range(n-1,-1,-1):
            r=bytearray(st)
            for x in range(n):
                if al[y*n+x]==0:r[x//8]|=128>>(x%8)
            mk+=bytes(r)
        items.append((n,struct.pack('<IiiHHIIiiII',40,n,n*2,1,32,0,0,0,0,0,0)+b''.join(rows)+mk))
    off=6+16*len(items); h=struct.pack('<HHH',0,1,len(items)); body=b''
    for n,d in items: h+=struct.pack('<BBBBHHII',n%256,n%256,0,0,1,32,len(d),off+len(body)); body+=d
    open(path,'wb').write(h+body)
    for n in fr:
        i=Image.open(path); i.size=(n,n); i.load(); assert i.convert('RGBA').tobytes()==fr[n].tobytes(),n
o='/mnt/user-data/outputs/'
A,f=small(G); ico(f,o+'Theseus.ico'); big(A[128],1024).save(o+'Theseus-logo-large.png')
B,r=small(RED); ico(r,o+'Theseus-alert.ico')
sh=Image.new('RGBA',(1160,620),(236,236,240,255)); ImageDraw.Draw(sh).rectangle([580,0,1160,620],fill=(28,28,32,255))
for ox in(0,580):
    for k,(aa,ff) in enumerate(((A,f),(B,r))):
        sh.alpha_composite(ff[256],(ox+10+k*280,10)); x=ox+10+k*280
        for n in(16,20,24,32,48,64): sh.alpha_composite(ff[n],(x,290)); x+=n+8
        x=ox+10+k*280
        for n in(16,32): sh.alpha_composite(big(ff[n],128),(x,400)); x+=138
sh.save('final.png'); print('ok')
