# Build LEGACY33_MOPP_TEMPLATE.HKX from a Home Havok 3.3 collision file with MOPP bodies:
# keep the root container (Physics Data only), hkPhysicsData, hkPhysicsSystem (one body), the first
# body's hkRigidBody / hkMoppBvTreeShape / hkSimpleMeshShape / hkMoppCode / hkFixedRigidMotion and the
# data-section hkClass the class index points at; drop the rest (scene data, other bodies).
import struct,sys
src,dst=sys.argv[1],sys.argv[2]
d=bytearray(open(src,'rb').read())
U32=lambda o:struct.unpack('>I',d[o:o+4])[0]
def P32(b,o,v): b[o:o+4]=struct.pack('>I',v)
FF=0xffffffff
nsec=U32(0x14); secs=[]
for i in range(nsec):
  h=0x40+i*0x30
  secs.append(dict(h=h,tag=d[h:h+20].split(b'\0')[0].decode(),abs=U32(h+0x14),loc=U32(h+0x18),glob=U32(h+0x1c),virt=U32(h+0x20),exp=U32(h+0x24),imp=U32(h+0x28),end=U32(h+0x2c)))
assert [s['tag'] for s in secs]==['__classnames__','__classindex__','__dataindex__','__data__','__types__']
cn=secs[0]; names={}; p=cn['abs']
while p<cn['abs']+cn['loc'] and d[p]!=0xff:
  e=d.index(b'\0',p); names[p-cn['abs']]=d[p:e].decode(); p=e+1
S=secs[3]; A=S['abs']
loc=[(U32(o),U32(o+4)) for o in range(A+S['loc'],A+S['glob'],8) if U32(o)!=FF]
glo=[(U32(o),U32(o+4),U32(o+8)) for o in range(A+S['glob'],A+S['virt'],12) if U32(o)!=FF]
vir=[(U32(o),U32(o+4),U32(o+8)) for o in range(A+S['virt'],A+S['imp'],12) if U32(o)!=FF]
DI=secs[2]; dient=[(U32(DI['abs']+o),U32(DI['abs']+o+4),U32(DI['abs']+o+8)) for o in range(0,DI['loc'],12)]
CI=secs[1]; cient=[(U32(CI['abs']+o),U32(CI['abs']+o+4)) for o in range(0,CI['loc'],8)]
cls={o:names[c] for o,s,c in vir}
starts=sorted(set(o for s,o,c in dient if s==3))
assert starts[0]==0
def chunk_of(off):
  import bisect
  i=bisect.bisect_right(starts,off)-1; return starts[i]
def chunk_end(st):
  i=starts.index(st); return starts[i+1] if i+1<len(starts) else S['loc']
phys=[o for o,c in cls.items() if c=='hkPhysicsData'][0]
system=[o for o,c in cls.items() if c=='hkPhysicsSystem'][0]
body=min(o for o,c in cls.items() if c=='hkRigidBody')
G={s:(t,o) for s,t,o in glo}; L=dict(loc)
mopp=G[body+28+0][1]; motion=G[body+88][1]
mesh=G[mopp+12][1]; code=G[mopp+16][1]
print('phys',phys,'system',system,'body',body,'mopp',mopp,'mesh',mesh,'code',code,'motion',motion)
# the data-section hkClass the class index points at
dataclass=[o for s,o in cient if s==3]
regions=[(0,chunk_end(0)),(phys,chunk_end(phys)),(system,chunk_end(system))]
for o in (body,mopp,mesh,code,motion): regions.append((o,chunk_end(o)))
for o in dataclass:
  nxt=min(x for x in starts if x>o); regions.append((o,nxt))
regions=sorted(set(regions))
for a,b in regions: print('keep',a,b,cls.get(a))
# edits: root keeps the Physics Data variant only; the system keeps one body
root_arr=L[0]
variants=[root_arr+12*i for i in range(U32(A+4))]
def vname(v): return d[A+L[v]:A+L[v]+20].split(b'\0')[0]
pv=[v for v in variants if vname(v)==b'Physics Data'][0]
drop_src=set()
for v in variants:
  if v!=pv: drop_src.update(range(v,v+12))
rb_arr=L[system+8]; nrb=U32(A+system+12)
drop_src.update(range(rb_arr+4,rb_arr+4*nrb))
def inside(o): return any(a<=o<b for a,b in regions)
newoff={}; out=bytearray()
for a,b in regions:
  while len(out)%16: out.append(0xff)
  base=len(out); newoff[(a,b)]=base; out+=d[A+a:A+b]
def remap(o):
  for (a,b),n in newoff.items():
    if a<=o<b: return n+o-a
  # one past the end of a kept region (empty arrays)
  for (a,b),n in newoff.items():
    if o==b: return n+o-a
  raise Exception(f'reference to dropped data 0x{o:x}')
nloc=[];nglo=[];nvir=[]
for s,t in loc:
  if s in drop_src or not inside(s): continue
  if s==0: t=pv
  nloc.append((remap(s),remap(t)))
for s,t,o in glo:
  if s in drop_src or not inside(s): continue
  nglo.append((remap(s),t,remap(o) if t==3 else o))
for s,t,o in vir:
  if not inside(s): continue
  nvir.append((remap(s),t,o))
P32(out,remap(4),1); P32(out,remap(8),(U32(A+8)&0xC0000000)|1)
P32(out,remap(system+12),1); P32(out,remap(system+16),(U32(A+system+16)&0xC0000000)|1)
ndi=[]
for s,o,c in dient:
  if s==3:
    if any(a==o for a,b in regions): ndi.append((3,remap(o),c))
  else: ndi.append((s,o,c))
nci=[(s,remap(o) if s==3 else o) for s,o in cient]
# assemble
def tab(rows,w):
  b=bytearray()
  for r in rows:
    for x in r: b+=struct.pack('>I',x)
  return b
while len(out)%16: out.append(0xff)
lt=tab(sorted(nloc),2)
while len(lt)%16: lt+=b'\xff'
gt=tab(sorted(nglo),3)
while len(gt)%16: gt+=b'\xff'
vt=tab(sorted(nvir),3)
while len(vt)%16: vt+=b'\xff'
datasec=out+lt+gt+vt
dloc=len(out); dglob=dloc+len(lt); dvirt=dglob+len(gt); dimp=dvirt+len(vt)
dibytes=tab(ndi,3)
while len(dibytes)%16: dibytes+=b'\xff'
cibytes=tab(nci,2)
assert len(cibytes)==CI['loc']
# file: header + section headers up to first section abs, then sections
f=bytearray(d[:secs[0]['abs']])
bodies=[]
for i,s in enumerate(secs):
  if i==1: blob=bytearray(d[s['abs']:s['abs']+s['imp']]); blob[:len(cibytes)]=cibytes
  elif i==2: blob=dibytes
  elif i==3: blob=datasec
  else: blob=d[s['abs']:s['abs']+s['imp']]
  while len(f)%16: f.append(0xff)
  absn=len(f); f+=blob
  h=s['h']; P32(f,h+0x14,absn)
  if i==2:
    for k in (0x18,0x1c,0x20,0x24,0x28): P32(f,h+k,len(dibytes))
  if i==3:
    P32(f,h+0x18,dloc);P32(f,h+0x1c,dglob);P32(f,h+0x20,dvirt);P32(f,h+0x24,FF);P32(f,h+0x28,dimp);P32(f,h+0x2c,FF)
while len(f)%16: f.append(0xff)
open(dst,'wb').write(f)
print('written',len(f))
