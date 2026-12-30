import json
D='project/'
def img(w,h,k): return f'src="/_blob/{k}" alt="" style="flex: none; width: {w}px; height: {h}px'
H,S='8abfe54a3be31b9b40dbd23d3731a353','d6ce952c257d05eac911efc9c7d6a8ea'
c=json.load(open(D+'canvas.json'))
for f,w,h,n,extra in [('BadMod',44,67,48,40),('AlreadyRan',44,67,48,30),('WorthALook',44,67,48,30),('ModUpdates',44,67,48,30),('Main',32,49,28,0)]:
  p=D+f+'.dc.html';s=open(p).read();a=img(w,h,H);print(f,s.count(a));assert a in s
  s=s.replace(a,img(n,n,S))
  if extra:
    b=c['boards'][f+'.dc.html'];o=b['h'];b['h']=o-extra
    s=s.replace(f'height: {o}px',f'height: {o-extra}px').replace(f'"height":{o}',f'"height":{o-extra}')
  open(p,'w').write(s)
json.dump(c,open(D+'canvas.json','w'))
