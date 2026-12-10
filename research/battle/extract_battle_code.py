"""Isolate the battle code of The Legend of Dragoon from your own US Disc 4, and write readable listings of it.

    python research/battle/extract_battle_code.py "Legend of Dragoon, The (USA) (Disc 4).bin" research/battle/out

Needs Python 3 with capstone (pip install capstone) for the machine-code listings. It writes:

  code/MAIN.bin         the main program, unpacked from SCUS_945.86 (BPE at file offset 0xa00); runs at 0x80010000
  code/BTTL.bin         the battle overlay, unpacked; runs at 0x800c6688 (camera, combatants, battle flow)
  code/S_BTLD.bin       battle data overlay, unpacked; runs at 0x800fb778 while a battle loads
  code/S_EFFE.bin       battle effects overlay, unpacked; same slot (0x800fb778) once the battle runs
  code/camera_script.bin   DRGN1 file 401: the camera "director" script (237 camera routines)
  code/player_script.bin   the party members' battle script (S_BTLD's packed inner file)
  camera_code.s         BTTL's camera system disassembled and labelled (symbols.tsv), with its dispatch tables
  camera_script.txt     the camera script, following its control flow, each routine labelled "camera N"
  player_script.txt     the player script, the same way
  checks.txt            what was checked against the disc, and the result

The overlay addresses were found from the code itself: they're the bases where each file's own calls land on its
own function starts. Everything is read from your disc; nothing from the game is in this folder's tools.
"""
import os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE); sys.path.insert(0, os.path.join(HERE, '..', '..', 'tools'))
import psxiso, lod, scriptdis, scriptflow

MAIN_BASE, SLOT1, SLOT2 = 0x80010000, 0x800c6688, 0x800fb778
CAMERA_SCRIPT = 401                       # DRGN1 file
CAMERA_ROUTINES = 0x9764                  # the camera script's routine table (its main loop: gosub_table var[44])
TABLES = [  # BTTL's camera dispatch tables: (address, entries, what they hold)
    (0x800fabbc, 8, 'set viewpoint, by mode (script call 33)'), (0x800fabdc, 8, 'set refpoint, by mode (call 34)'),
    (0x800fabfc, 8, 'move viewpoint, by mode (call 35)'), (0x800fac1c, 8, 'viewpoint, by mode (call 37)'),
    (0x800fac3c, 8, 'accelerate viewpoint, by mode (call 39)'),
    (0x800fac5c, 8, 'move refpoint, by mode (call 36)'), (0x800fac7c, 8, 'refpoint, by mode (call 38)'),
    (0x800fac9c, 8, 'accelerate refpoint, by mode (call 40)'),
    (0x800facbc, 24, 'viewpoint: per-frame step, by state'), (0x800fad1c, 24, 'refpoint: per-frame step, by state'),
    (0x800fad7c, 8, 'refpoint: measure a component, by mode (call 42)'), (0x800fad9c, 8, 'viewpoint: measure a component, by mode (call 42)')]

def symbols():
    out = {}
    for l in open(os.path.join(HERE, 'symbols.tsv')):
        if l.startswith('0x'):
            a, seg, layer, name, src = l.rstrip('\n').split('\t'); out[int(a, 16)] = (seg, layer, name)
    return out

class Image:
    """Battle-time memory: BTTL and one second-slot overlay over MAIN."""
    def __init__(s, main, bttl, slot2):
        s.parts = [(SLOT1, bttl), (SLOT2, slot2), (MAIN_BASE, main)]
    def word(s, a):
        for base, b in s.parts:
            if base <= a < base + len(b) - 3: return struct.unpack_from('<I', b, a - base)[0]
        raise KeyError(hex(a))

def disassemble(img, start, end, syms):
    import capstone
    md = capstone.Cs(capstone.CS_ARCH_MIPS, capstone.CS_MODE_MIPS32 + capstone.CS_MODE_LITTLE_ENDIAN)
    lines = []
    for pc in range(start, end, 4):
        w = img.word(pc); ins = list(md.disasm(struct.pack('<I', w), pc))
        txt = ('%s %s' % (ins[0].mnemonic, ins[0].op_str)).strip() if ins else '.word 0x%08x' % w
        note = ''
        if w >> 26 == 3:
            t = ((w & 0x3ffffff) << 2) | 0x80000000
            if t in syms: note = '  ; ' + syms[t][2]
        lines.append('  %08x  %08x  %-40s%s' % (pc, w, txt, note))
    return lines

def main():
    disc_path, out = sys.argv[1], sys.argv[2]
    os.makedirs(os.path.join(out, 'code'), exist_ok=True)
    d = psxiso.Disc(disc_path); files = {n.upper(): (l, sz) for n, l, sz in d.walk()}
    def get(name):
        l, sz = files[name]; return d.data(l, sz)
    scus = get('/SCUS_945.86'); assert scus[0xa04:0xa08] == b'BPE\x1a', 'not the US Disc 4 SCUS_945.86'
    code = {'MAIN': lod.bpe(scus[0xa00:]), 'BTTL': lod.unpack(get('/OVL/BTTL.OV_')),
            'S_BTLD': lod.unpack(get('/OVL/S_BTLD.OV_')), 'S_EFFE': lod.unpack(get('/OVL/S_EFFE.OV_'))}
    drgn1 = lod.mrg_entries(get('/SECT/DRGN1.BIN'))
    cam = lod.unpack(drgn1[CAMERA_SCRIPT]); player = lod.bpe(code['S_BTLD'][4:])
    for k, v in list(code.items()) + [('camera_script', cam), ('player_script', player)]:
        open(os.path.join(out, 'code', k + '.bin'), 'wb').write(v)
    syms = symbols(); checks = []

    # ---- checks against the disc
    img = Image(code['MAIN'], code['BTTL'], code['S_EFFE'])
    cam_fns = sorted(a for a, (seg, layer, n) in syms.items() if layer == 'camera' and seg == 'BTTL')
    starts = sum(1 for a in cam_fns if (img.word(a) & 0xffff8000) == 0x27bd8000 or img.word(a - 8) == 0x03e00008)
    checks.append('camera functions that begin a function in BTTL: %d of %d' % (starts, len(cam_fns)))
    tab_ok = tab_n = 0
    for a, n, what in TABLES:
        for i in range(n):
            tab_n += 1; tab_ok += img.word(a + 4 * i) in syms
    checks.append('camera dispatch-table entries that point at a known camera function: %d of %d' % (tab_ok, tab_n))
    setup = [img.word(0x800c76a0 + 4 * i) for i in range(24)]
    checks.append('battle viewport setup (BTTL 0x800c76a0): display width 320 %s, projection plane 320 %s, VSync mode 3 %s' % (
        0x24040140 in setup, setup.count(0x24040140) >= 2, 0x24020003 in setup))
    upd = [img.word(0x8001890c + 4 * i) for i in range(4)]
    checks.append('MAIN 0x8001890c (each battle frame) calls the camera update 0x800d8f10 first: %s' % (0x0c0363c4 in upd))

    # ---- camera_code.s
    L = ['; The Legend of Dragoon (US Disc 4): the battle camera, BTTL (loaded at 0x%08x).' % SLOT1,
         '; Names: symbols.tsv. Generated by extract_battle_code.py from your disc.', '']
    allstarts = sorted(syms)
    for a in cam_fns:
        nxt = next((b for b in allstarts if b > a), a + 0x400); nxt = min(nxt, a + 0x1000)
        L.append('%s:   ; 0x%08x' % (syms[a][2], a)); L += disassemble(img, a, nxt, syms); L.append('')
    L.append('; ---- dispatch tables')
    for a, n, what in TABLES:
        L.append('table_%08x:   ; %s' % (a, what))
        for i in range(n):
            v = img.word(a + 4 * i); L.append('  [%2d] 0x%08x  %s' % (i, v, syms.get(v, ('', '', '?'))[2]))
        L.append('')
    open(os.path.join(out, 'camera_code.s'), 'w').write('\n'.join(L) + '\n')

    # ---- camera_script.txt: routines by camera number
    W = struct.unpack('<%dI' % (len(cam) // 4), cam[:len(cam) // 4 * 4])
    n_routines = 0; names = {}
    while True:
        v = struct.unpack('<i', struct.pack('<I', W[CAMERA_ROUTINES // 4 + n_routines]))[0]
        t = CAMERA_ROUTINES + 4 * v
        if not (0 < t < len(cam)) or v == 0: break
        names.setdefault(t, []).append(n_routines); n_routines += 1
    entries = sorted(set(struct.unpack_from('<16I', cam, 0)))
    txt, tabs = scriptflow.listing(cam, entries + sorted(names), {a: 'camera ' + ', '.join(map(str, v)) for a, v in names.items()})
    head = ['; DRGN1 file %d: the battle camera script. Any script asks for camera N by writing N to var[44]; this script' % CAMERA_SCRIPT,
            '; then runs routine N every frame (its main loop at 0x40). Most routines step through stages: var[88] is the',
            '; stage, a routine increments it when a stage is done. %d routines, table at 0x%x.' % (n_routines, CAMERA_ROUTINES),
            '; var[59] = the combatant taking its turn, var[80] = the combatant the camera follows, var[81] = the target.',
            '; Coordinates are 8-bit fixed point (divide by 256); angles are 4096 to a turn.', '']
    open(os.path.join(out, 'camera_script.txt'), 'w').write('\n'.join(head) + txt + '\n')
    checks.append('camera script: %d routines in its table' % n_routines)

    # ---- player_script.txt
    pent = sorted(set(struct.unpack_from('<32I', player, 0)))
    ptxt, _ = scriptflow.listing(player, pent, {a: 'entry point' for a in pent})
    lin = '\n'.join('%05x  %s' % (o, t) for o, t, _ in scriptdis.decode(struct.unpack('<%dI' % (len(player) // 4), player[:len(player) // 4 * 4])))
    open(os.path.join(out, 'player_script.txt'), 'w').write(
        '; The party\'s battle script (S_BTLD inner file). Followed from its 32 entry points; a straight decode of every\n'
        '; word follows it, since parts are reached through computed jumps.\n\n' + ptxt + '\n\n; ---- every word, in order\n' + lin + '\n')
    open(os.path.join(out, 'checks.txt'), 'w').write('\n'.join(checks) + '\n')
    print('\n'.join(checks))

if __name__ == '__main__':
    main()
