import sys, hashlib, json; sys.path.insert(0, __import__('os').path.dirname(__import__('os').path.abspath(__file__)))
from objrender import *
from subrender import assign
from texslot import BLOCKS
from slotmatch import count_objs
from slotgrid_lib import relocate, best_anim
from PIL import Image, ImageDraw
src=sys.argv[1]; tag=sys.argv[2]
d=open(src,'rb').read(); top=mrg_entries(d)
seen={}; order=[]
for ti,e in enumerate(top):
    if not e.startswith(b'MRG\x1a'): continue
    try: se=mrg_entries(e,1)
    except Exception: continue
    if len(se)<36: continue
    starts=[]
    for i in range(0,len(se)-3,33):
        if len(se[i])>16 and se[i][12:16]==b'\x41\x00\x00\x00': starts.append(i)
        else: break
    if not starts: continue
    for k,s in enumerate(starts):
        h=hashlib.md5(se[s]+b''.join(se[-3:])[:4096]).hexdigest()[:10]
        hm=hashlib.md5(se[s]).hexdigest()[:10]
        if hm in seen: seen[hm]['where'].append((ti,k)); continue
        seen[hm]=dict(where=[(ti,k)], nanims=sum(1 for j in range(s+1,s+33) if len(se[j])>16))
        order.append(hm)
print('unique models',len(order))
json.dump(seen,open(f'{tag}_catalog.json','w'))
# render sheet
cells=[]
for hm in order:
    ti,k=seen[hm]['where'][0]; se=mrg_entries(top[ti],1); s=k*33
    vr=load_vram(se[-3:])
    try:
        n=count_objs(se); ol=[parse_tmd(se[q*33][12:]) for q in range(n)]; sl=assign(vr,ol)
        objs=ol[k]; an=best_anim(se,k,objs)
        if sl.get(k) is not None: objs=relocate(objs,*BLOCKS[sl[k]])
        img=render_object(objs,an,vr,(80,112),yaw=0)
        rgb=to_rgb(img); rgb[img==0]=(205,205,215)
    except Exception as ex:
        rgb=np.full((112,80,3),90,np.uint8)
    im=Image.fromarray(rgb); dr=ImageDraw.Draw(im); dr.text((2,1),f"{len(cells)}",fill=(200,0,0))
    cells.append(np.array(im))
cols=16; rows=(len(cells)+cols-1)//cols
sheet=np.full((rows*112,cols*80,3),255,np.uint8)
for i,c in enumerate(cells): sheet[(i//cols)*112:(i//cols+1)*112,(i%cols)*80:(i%cols+1)*80]=c
Image.fromarray(sheet).save(f'{tag}_sheet.png')
json.dump(order,open(f'{tag}_order.json','w'))
