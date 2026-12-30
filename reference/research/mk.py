import re,struct,zipfile,json,os,collections
B=open('cls/ioc/A.class','rb').read();old=b'PLACEHOLDER_IOC';L=[]
def jar(k,s):
  u=s.encode('utf8');i=B.find(old)
  if len(u)>60000:return
  c=B[:i-2]+struct.pack('>H',len(u))+u+B[i+len(old):]
  p=f'jars/{len(L):04d}.jar';z=zipfile.ZipFile(p,'w');z.writestr('fabric.mod.json','{"schemaVersion":1,"id":"ioc","version":"1","entrypoints":{"main":["ioc.A::init"]}}');z.writestr('ioc/A.class',c);z.close();L.append((k,os.path.abspath(p),s))
os.makedirs('jars',exist_ok=True)
J=open('/home/claude/cmp/jSus/src/main/java/com/github/NeRdTheNed/jSus/detector/checker/Checkers.java').read()
J=re.sub(r'(?m)^\s*//.*$','',J);un=lambda s:json.loads('"'+s.replace("\\'","'")+'"')
seen=set()
for m in re.finditer(r'final String\[\] (\w+) = \{(.*?)\n\s*\};',J,re.S):
  if m.group(1)=='begignStrings':continue
  for q in re.findall(r'"((?:[^"\\]|\\.)*)"',m.group(2)):
    s=un(q)
    if s not in seen:seen.add(s);jar('jSus:'+m.group(1),s)
for q,l in re.findall(r'susMap\.put\("((?:[^"\\]|\\.)*)", TestResult\.TestResultLevel\.(VIRUS|STRONG_SUS)',J):
  s=un(q)
  if s not in seen:seen.add(s);jar('jSus:'+l,s)
for f in os.listdir('/home/claude/cmp/jneedle/api/src/dbGen/kotlin/dev/kosmx/needle/dbGen/db'):
  for q in re.findall(r'LdcInsnNode\("([^"]+)"\)',open('/home/claude/cmp/jneedle/api/src/dbGen/kotlin/dev/kosmx/needle/dbGen/db/'+f).read()):
    if q not in seen:seen.add(q);jar('jneedle',q)
json.dump(L,open('list.json','w'));print(collections.Counter(x[0] for x in L))
