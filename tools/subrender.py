import sys, json; sys.path.insert(0, __import__('os').path.dirname(__import__('os').path.abspath(__file__)))
from objrender import *
from texslot import BLOCKS
from slotmatch import obj_rows, block_rows, count_objs
from slotgrid_lib import relocate, best_anim
from PIL import Image, ImageDraw
def assign(vr, objlist):
    br=[block_rows(vr,bx,by) for bx,by in BLOCKS]
    used=set(); res={}
    cand=[]
    for k,objs in enumerate(objlist):
        r=obj_rows(objs)
        if not r: res[k]=None; continue
        opts=[(0 if max(br[i])==max(r) else 1, max(br[i])-max(r), i) for i in range(len(br)) if br[i] and r<=br[i]]
        cand.append((len(opts),k,sorted(opts)))
    for _,k,opts in sorted(cand):
        for o in opts:
            if o[2] not in used: res[k]=o[2]; used.add(o[2]); break
        else: res[k]=opts[0][2] if opts else None
    return res
if __name__=='__main__':
    top=mrg_entries(open(__import__('os').environ.get('DRGN','DRGN24.BIN'),'rb').read())
    rows=[]
    for ti in [int(x) for x in sys.argv[1].split(',')]:
        se=mrg_entries(top[ti],1); vr=load_vram(se[-3:]); n=count_objs(se)
        objlist=[parse_tmd(se[k*33][12:]) for k in range(n)]
        slots=assign(vr,objlist); print(ti,slots)
        cells=[]
        for k,objs in enumerate(objlist):
            an=best_anim(se,k,objs)
            o2=relocate(objs,*BLOCKS[slots[k]]) if slots[k] is not None else objs
            try: img=render_object(o2,an,vr,(72,108),yaw=0)
            except Exception: img=np.zeros((108,72),np.uint16)
            rgb=to_rgb(img); rgb[img==0]=(205,205,215); im=Image.fromarray(rgb); ImageDraw.Draw(im).text((1,0),f'{ti}.{k}',fill=(200,0,0)); cells.append(np.array(im))
        row=np.concatenate(cells,1); pad=np.full((108,72*14-row.shape[1],3),255,np.uint8) if row.shape[1]<72*14 else np.zeros((108,0,3),np.uint8)
        rows.append(np.concatenate([row[:, :72*14],pad],1))
    g=np.concatenate(rows,0); Image.fromarray(g).resize((g.shape[1]*2,g.shape[0]*2),Image.NEAREST).save(sys.argv[2])
