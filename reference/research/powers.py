import zipfile,struct,re,io,sys,glob,os,json,collections
def cp(b):
  if b[:4]!=b'\xca\xfe\xba\xbe': return None
  n=struct.unpack('>H',b[8:10])[0];p=10;C=[None]*n;i=1
  while i<n:
    t=b[p]
    if t==1: l=struct.unpack('>H',b[p+1:p+3])[0];C[i]=(1,b[p+3:p+3+l].decode('utf8','replace'));p+=3+l
    elif t in(3,4,9,10,11,12,17,18): C[i]=(t,)+struct.unpack('>HH',b[p+1:p+5]);p+=5
    elif t in(5,6): C[i]=(t,);p+=9;i+=1
    elif t in(7,8,16,19,20): C[i]=(t,struct.unpack('>H',b[p+1:p+3])[0]);p+=3
    elif t==15: C[i]=(t,);p+=4
    else: return None
    i+=1
  g=lambda k:C[k][1] if C[k] and C[k][0]==1 else ''
  refs=set();strs=set()
  for c in C:
    if not c: continue
    if c[0] in(9,10,11):
      o=g(C[c[1]][1]);nt=C[c[2]];refs.add(o+'.'+g(nt[1])+g(nt[2]))
    elif c[0]==8: strs.add(g(c[1]))
  return refs,strs
P={
 'internet':r'^(java/net/(URL\.open|URLConnection|HttpURLConnection|Socket\.|ServerSocket|DatagramSocket|http/HttpClient)|javax/net/ssl/|java/nio/channels/(Async)?(Server)?SocketChannel\.(open|connect)|org/apache/http/|okhttp3/|io/netty/bootstrap/|org/java_websocket/|java/net/InetAddress\.getBy)',
 'start programs':r'^(java/lang/ProcessBuilder\.|java/lang/Runtime\.exec)',
 'load code':r'^(java/net/URLClassLoader\.|java/lang/ClassLoader\.defineClass|java/lang/invoke/MethodHandles\$Lookup\.define|java/lang/instrument/|com/sun/tools/attach/|javax/script/|jdk/jshell/|java/util/jar/JarInputStream\.)|\.defineClass\(',
 'native code':r'^(java/lang/System\.load|java/lang/Runtime\.load|com/sun/jna/(Native|Library|NativeLibrary|Function)\.|java/lang/foreign/(Linker|SymbolLookup)\.)',
 'login token':r'(\.getAccessToken\(|\.method_1674\(|\.func_148254_d\(|\.m_92547_\(|\.func_111286_b\(|\.getSessionId\(|net/minecraft/client/User\.accessToken|class_320\.field_1983)',
 'type for you':r'(\.sendChatCommand\(|\.sendCommand\(|\.method_45730\(|\.method_45731\(|\.method_45729\(|\.sendUnsignedCommand\(|\.sendChatMessage\(|ClientPacketListener\.sendChat\()',
 'screen or keys':r'^(java/awt/Robot\.|org/jnativehook/|com/github/kwhat/jnativehook)',
 'clipboard':r'(java/awt/datatransfer/Clipboard\.|Toolkit\.getSystemClipboard|glfwGetClipboardString|KeyboardHandler\.getClipboard|class_309\.method_1460)',
 'decrypt':r'^javax/crypto/Cipher\.',
 'edit jars':r'^(java/util/zip/ZipOutputStream|java/util/jar/JarOutputStream)\.<init>',
}
S={
 'other apps folders':r'(?i)(\bAPPDATA\b|LOCALAPPDATA|AppData[\\/]|Application Support|User Data[\\/]|leveldb|\.ssh[\\/]|wallet\.dat|launcher_accounts|accounts\.json|\\Startup\\|LaunchAgents|CurrentVersion\\Run)',
}
RX={k:re.compile(v) for k,v in P.items()};SX={k:re.compile(v) for k,v in S.items()}
HOST=re.compile(r'(?i)\b(?:https?|wss?|ftp|tcp)://([a-z0-9.-]+\.[a-z]{2,}|\d+\.\d+\.\d+\.\d+)')
NAT=re.compile(r'\.(dll|so|dylib|jnilib|exe|bat|ps1|vbs|sh)$',re.I)
def feats(data,depth=0,pre=''):
  F=dict(powers=collections.defaultdict(set),hosts=set(),natives=set(),nested={},classes=0,short=0,ep=set(),mix=set(),names=set(),id=None,ver=None)
  z=zipfile.ZipFile(io.BytesIO(data))
  for e in z.infolist():
    n=e.filename
    if n.endswith('.class') and e.file_size<8e6:
      F['classes']+=1; r=None
      try:r=cp(z.read(e))
      except Exception:pass
      if len(n.split('/')[-1])<=8 and not n.split('/')[-1][:-6].isdigit(): F['short']+=1
      F['names'].add(n)
      if not r: continue
      for k,x in RX.items():
        for q in r[0]:
          if x.search(q): F['powers'][k].add(n);break
      for q in r[1]:
        for k,x in SX.items():
          if x.search(q): F['powers'][k].add(n)
        for h in HOST.findall(q): F['hosts'].add(h.lower())
    elif NAT.search(n): F['natives'].add(n.split('/')[-1])
    elif n.endswith('.jar') and depth<4:
      try:
        b=z.read(e);f=feats(b,depth+1);F['nested'][f['id'] or re.sub(r'[-_]?v?\d.*','',n.split('/')[-1])]=f
      except Exception:pass
    elif n=='fabric.mod.json' or n=='quilt.mod.json':
      try:
        j=json.loads(z.read(e).decode('utf8'),strict=False);F['id']=j.get('id') or j.get('quilt_loader',{}).get('id');F['ver']=j.get('version')
        for k,v in (j.get('entrypoints') or {}).items(): F['ep'].add(k)
      except Exception:pass
  return F
def flat(F,own=True):
  P=set(k for k,v in F['powers'].items() if v);H=set(F['hosts']);N=set(F['natives']);J=set(F['nested'])
  for f in F['nested'].values():
    a,b,c,d=flat(f);P|=a;H|=b;N|=c;J|=d
  return P,H,N,J
