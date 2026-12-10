import sys; sys.path.insert(0, __import__('os').path.dirname(__import__('os').path.abspath(__file__)))
from objrender import *
BLOCKS=[(576+p*64+b*16, 256+r*128) for p in range(3) for r in range(2) for b in range(4) if not (p==2 and r==1)]
def score(vr, objs, bx, by):
    tot=0; good=0
    for o in objs:
        for p in o['prims']:
            if not p.get('tex'): continue
            cy=(p['cba']>>6)-368+by+112
            cx=bx
            clut=vr.m[cy, cx:cx+16]
            for (u,v) in p['uv']+[tuple(np.mean(p['uv'],0).astype(int))]:
                tot+=1
                w=vr.m[by+v, bx+u//4]; idx=(w>>((u&3)*4))&15
                if clut.any() and clut[idx]!=0: good+=1
    return good/max(tot,1)
if __name__=='__main__':
    top=mrg_entries(open('discs/x4/DRGN24.BIN','rb').read())
    ti=int(sys.argv[1]); se=mrg_entries(top[ti],1); vr=load_vram(se[-3:])
    n=0
    while n*33<len(se)-3 and len(se[n*33])>16 and se[n*33][12:16]==b'A\x00\x00\x00': n+=1
    for k in range(n):
        objs=parse_tmd(se[k*33][12:])
        sc=[score(vr,objs,bx,by) for bx,by in BLOCKS]
        print(k, ' '.join('%3d'%(s*100) for s in sc), ' best', int(np.argmax(sc)))
