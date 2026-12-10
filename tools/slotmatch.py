import sys; sys.path.insert(0, __import__('os').path.dirname(__import__('os').path.abspath(__file__)))
from objrender import *
from texslot import BLOCKS
def obj_rows(objs):
    s=set()
    for o in objs:
        for p in o['prims']:
            if p.get('tex'): s.add((p['cba']>>6)-368)
    return s
def block_rows(vr,bx,by):
    return {r for r in range(-112,16) if 0<=by+112+r<512 and vr.m[by+112+r,bx:bx+16].any() and r>=0}
def count_objs(se):
    n=0
    while n*33<len(se)-3 and len(se[n*33])>16 and se[n*33][12:16]==b'A\x00\x00\x00': n+=1
    return n
if __name__=='__main__':
    top=mrg_entries(open('discs/x4/DRGN24.BIN','rb').read())
    for ti in [int(x) for x in sys.argv[1].split(',')]:
        se=mrg_entries(top[ti],1); vr=load_vram(se[-3:]); n=count_objs(se)
        br=[block_rows(vr,bx,by) for bx,by in BLOCKS]
        print('submap',ti,'blocks:',' '.join(f'{i}:{max(b)+1 if b else 0}' for i,b in enumerate(br)))
        for k in range(n):
            r=obj_rows(parse_tmd(se[k*33][12:]))
            match=[i for i,b in enumerate(br) if b and r<=b and max(b)==max(r)]
            print('  obj',k,'rows',sorted(r)[-1]+1 if r else 0,'exact-match blocks',match)
