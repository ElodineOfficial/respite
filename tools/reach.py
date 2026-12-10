import sys,math; sys.path.insert(0, __import__('os').path.dirname(__import__('os').path.abspath(__file__)))
from mapscene import *
M=load_maps(sys.argv[1])
EXITS={41:[(14,24),(5,29)],40:[(4,5,7)],43:[(5,6)]}
EXTRA={int(k):tuple(int(v) for v in vs.split('+')) for k,vs in (a.split(':') for a in sys.argv[2:])}
for k,v in EXTRA.items(): EXITS[k]=[tuple(sorted(set(EXITS[k][0])|set(v)))]+EXITS[k][1:]
STARTS={40:(-26.8,-319.0),41:(-199.8,330.2),43:(-8.0,-84.0)}
import os
if os.environ.get('START41'): STARTS[41]=tuple(float(v) for v in os.environ['START41'].split(','))
def can(m,x,z,exitpolys):
    k,y=poly_at(m,x,z)
    if k<0: return False
    if k in exitpolys: return True
    sx,sy,_=project(m,np.array([x,y,z])); return 4<=sx[0]<m.bg.shape[1]-4 and 4<=sy[0]<m.bg.shape[0]-4
for mid,(x0,z0) in STARTS.items():
    m=M[mid]; allexit=set(p for g in EXITS[mid] for p in g)
    step=4.0; seen=set(); stack=[(round(x0/step),round(z0/step))]; reached=set()
    while stack:
        i,j=stack.pop()
        if (i,j) in seen: continue
        seen.add((i,j)); x,z=i*step,j*step
        if not can(m,x,z,allexit): continue
        k,_=poly_at(m,x,z)
        if k in allexit: reached.add(k); continue   # stepping on an exit polygon triggers travel
        for di,dj in ((1,0),(-1,0),(0,1),(0,-1)): stack.append((i+di,j+dj))
    for g in EXITS[mid]: print('map',mid,'exit group',g,'reachable' if reached & set(g) else 'NOT REACHABLE')
