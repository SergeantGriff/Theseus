import sys;sys.path.insert(0,'.')
from powers import *
import base64
M='./mods/'
# 1 what the 4 were
def w(f,p):
  F=feats(open(f,'rb').read());o=[]
  def r(F,pre):
    for c in F['powers'].get(p,[]):o.append(pre+c)
    for k,v in F['nested'].items():r(v,pre+k+'>')
  r(F,'');return o
print('modmenu',w('/home/claude/pairs/TerraformersMC__ModMenu/02__modmenu-22.0.0-beta.1.jar','load code'));print('krypton',w('/home/claude/pairs/astei__krypton/08__krypton-0.2.9.jar','start programs'))
for n in range(0,10):
  for f in glob.glob(f'/home/claude/pairs/TerraformersMC__ModMenu/{n:02d}__*'):print(os.path.basename(f),bool(w(f,'load code')))
# 2 bad updates: evasion jars from the checker's own tests -> which powers show
T={}
for t in glob.glob('/home/claude/src/mmc/tests/*.cjs'):
  s=open(t).read()
  for k,b in re.findall(r'"([\w-]+)"\s*:\s*"(UEsDB[A-Za-z0-9+/=]+)"',s):T[os.path.basename(t)[:-9]+':'+k]=base64.b64decode(b)
os.makedirs('ev',exist_ok=True);L=[]
C=collections.Counter()
for k,b in T.items():
  p='ev/'+re.sub(r'\W','_',k)+'.jar';open(p,'wb').write(b);
  try:a=flat(feats(b))
  except Exception as e:continue
  L.append([k,os.path.abspath(p),sorted(a[0])])
json.dump(L,open('ev.json','w'));print('test jars',len(L))
# 3 combos over the real mods
for f in sorted(glob.glob(M+'*.jar')):
  a=flat(feats(open(f,'rb').read()))[0]
  s=a&{'login token','other apps folders','decrypt','start programs','screen or keys','edit jars'}
  if s:print(os.path.basename(f)[:44],sorted(a))
