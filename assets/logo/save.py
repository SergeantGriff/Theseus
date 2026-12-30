from logo import *
import struct,io
o='/mnt/user-data/outputs/'
import os; os.makedirs(o,exist_ok=True)
items=[]
for n in sorted(fr):
    b=io.BytesIO(); fr[n].save(b,'PNG')
    if n<256:
        im=fr[n]; px=im.tobytes('raw','BGRA'); rows=[px[i*n*4:(i+1)*n*4] for i in range(n)][::-1]
        al=im.getchannel('A').tobytes(); st=((n+31)//32)*4; mk=b''
        for y in range(n-1,-1,-1):
            r=bytearray(st)
            for x in range(n):
                if al[y*n+x]==0: r[x//8]|=128>>(x%8)
            mk+=bytes(r)
        data=struct.pack('<IiiHHIIiiII',40,n,n*2,1,32,0,0,0,0,0,0)+b''.join(rows)+mk
    else: data=b.getvalue()
    items.append((n,data))
off=6+16*len(items); h=struct.pack('<HHH',0,1,len(items)); body=b''
for n,d in items:
    h+=struct.pack('<BBBBHHII',n%256,n%256,0,0,1,32,len(d),off+len(body)); body+=d
open(o+'Theseus.ico','wb').write(h+body)
big(A64,1024).save(o+'Theseus-logo-large.png')
i=Image.open(o+'Theseus.ico'); print(sorted(i.info['sizes']))
for n in fr:
    i=Image.open(o+'Theseus.ico'); i.size=(n,n); i.load(); assert i.convert('RGBA').tobytes()==fr[n].tobytes() or print('diff',n)
p=Image.open(o+'Theseus-logo-large.png');print(p.size,p.mode,p.getpixel((0,0)))
