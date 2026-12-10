import copy, numpy as np
from objrender import pose
from tmd import read_anim
def relocate(objs,bx,by):
    o2=copy.deepcopy(objs)
    for o in o2:
        for p in o['prims']:
            if p.get('tex'):
                tp=p['tsb']; p['tsb']=(tp&~0x1f)|((bx//64)&15)|(((by//256)&1)<<4)
                p['uv']=[(u+(bx%64)*4, v+(by%256)) for u,v in p['uv']]
                cy=(p['cba']>>6)-368+by+112; p['cba']=(cy<<6)|(bx//16)
    return o2
def best_anim(se,k,objs):
    best=None
    for j in range(k*33+1,k*33+33):
        if len(se[j])<=16: continue
        a=read_anim(se[j])[0]
        if a.shape[1]!=len(objs): continue
        V=np.concatenate(pose(objs,a,0)); ext=np.ptp(V[:,0])*np.ptp(V[:,2])/max(np.ptp(V[:,1]),1)
        if best is None or ext<best[0]: best=(ext,a,j-k*33)
    return best[1] if best else None
