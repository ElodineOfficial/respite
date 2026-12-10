"""Differential test: the recompiled camera (app/Psx.cs + app/PsxCode.g.cs) against the game's own code running in
the emulator (camref.py). Random call sequences in every mode, combatants that move, frames in between; after every
call and every frame the whole camera struct, the lens (H) and the view matrix must be identical.

    python test_port.py CODE_DIR [SEQUENCES] [SEED]
"""
import os, random, struct, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); APP = os.path.join(HERE, '..', '..', 'app')
sys.path.insert(0, HERE)
from camref import CameraRef, CAMERA, CAMERA_SIZE
from psxcpu import Unimplemented, s32

def angle(r): return r.randrange(4096) << 8
def coord(r, span=9000): return r.randrange(-span, span) << 8

def make_call(r, scripts):
    n = r.choice([33, 34, 33, 34, 35, 36, 35, 36, 39, 40, 39, 40, 32, 37, 38, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50])
    mode = r.randrange(8); s = r.choice(scripts)
    xyz = [angle(r), angle(r), r.randrange(500, 12000) << 8] if mode & 1 else [coord(r), coord(r, 4000), coord(r)]
    ticks = r.randrange(1, 90)
    if n in (33, 34): p = [mode] + xyz + [s]
    elif n in (35, 36, 37, 38): p = [mode] + xyz + [r.randrange(2) if n < 37 else 0, ticks, r.randrange(16), s]
    elif n in (39, 40): p = [mode] + xyz + [ticks, r.randrange(2), r.choice([0, 0, r.randrange(1, 400) << 8]), r.randrange(16), s]
    elif n == 41: p = [r.randrange(3), 0]
    elif n == 42: p = [r.randrange(2), mode, r.randrange(3), s, 0]
    elif n == 43: p = [r.randrange(2), mode, r.randrange(3), s, 0]
    elif n == 44: p = [r.randrange(1, 40), r.randrange(0, 10), r.randrange(-8, 9), r.randrange(-8, 9)]
    elif n == 46: p = [r.randrange(-4096, 4096)]
    elif n == 47: p = [r.randrange(4)]
    elif n == 48: p = [r.randrange(100, 900)]
    elif n == 49: p = [0]
    elif n == 50: p = [r.randrange(3), r.randrange(100, 900), r.randrange(1, 60), r.randrange(0, 20)]
    else: p = []
    return n, p

def sequences(count, seed):
    r = random.Random(seed); out = []
    for _ in range(count):
        scripts = list(range(r.randrange(1, 6)))
        seq = ['reset'] + ['pos %d %d %d %d' % (i, r.randrange(-6000, 6000), r.randrange(-500, 0), r.randrange(-4000, 4000)) for i in scripts]
        for _ in range(r.randrange(3, 12)):
            n, p = make_call(r, scripts)
            seq.append('call %d %s' % (n, ' '.join(map(str, p))))
            for _ in range(r.randrange(1, 30)):
                if r.random() < 0.2:
                    i = r.choice(scripts); seq.append('pos %d %d %d %d' % (i, r.randrange(-6000, 6000), r.randrange(-500, 0), r.randrange(-4000, 4000)))
                seq.append('frame')
        out.append(seq)
    return out

def reference(code_dir, seq):
    lines = []; ref = None
    for l in seq:
        t = l.split()
        try:
            if t[0] == 'reset': ref = CameraRef(code_dir)
            elif t[0] == 'pos': ref.positions[int(t[1])] = [int(t[2]), int(t[3]), int(t[4])]
            elif t[0] == 'call':
                vals, rv = ref.call(int(t[1]), [int(x) for x in t[2:]])
                lines.append('ret %d%s' % (s32(rv), ''.join(' %d' % v for v in vals)))
            elif t[0] == 'frame':
                ref.frame(); cam, h = ref.state(); view = ref.cpu.bytes(0x800c3528, 0x20)
                lines.append('cam %s h %d view %s' % (cam.hex(), h, view.hex()))
        except (Unimplemented, NotImplementedError, KeyError) as e:
            lines.append('error'); return lines, True
    return lines, False

def build(code_dir):
    exe = os.path.join(tempfile.gettempdir(), 'TestPort.exe')
    gen = os.path.join(APP, 'PsxCode.g.cs')
    whole = os.environ.get('WHOLE')   # a folder of recompile_battle.py's output: test the whole program instead
    extra = ['-define:WHOLE', os.path.join(HERE, 'runtime', 'PsxProgram.cs')] + sorted(
        os.path.join(whole, f) for f in os.listdir(whole) if f.endswith('.g.cs')) if whole else []
    subprocess.check_call(['mcs', '-nologo', '-optimize+', '-nowarn:0164,0162,0168,0219,0649', '-out:' + exe, os.path.join(APP, 'Psx.cs'), gen, os.path.join(APP, 'ScriptVm.cs'), os.path.join(APP, 'BattleScripts.cs'), os.path.join(HERE, 'TestPort.cs')] + extra)
    mem = os.path.join(tempfile.gettempdir(), 'TestPort.mem')
    with open(mem, 'wb') as f:
        main = open(os.path.join(code_dir, 'MAIN.bin'), 'rb').read(); bttl = open(os.path.join(code_dir, 'BTTL.bin'), 'rb').read()
        from camref import BOOT_IDENTITY, IDENTITY
        for a, b in [(0x80010000, main), (0x800c6688, bttl)] + [(x, IDENTITY) for x in BOOT_IDENTITY]:
            f.write(struct.pack('<II', a, len(b)) + b)
    return exe, mem

def main():
    code_dir = sys.argv[1]; count = int(sys.argv[2]) if len(sys.argv) > 2 else 200; seed = int(sys.argv[3]) if len(sys.argv) > 3 else 1
    exe, mem = build(code_dir)
    seqs = sequences(count, seed); checked = skipped = 0; compared = 0
    for k, seq in enumerate(seqs):
        want, err = reference(code_dir, seq)
        if err: skipped += 1; continue
        tf = os.path.join(tempfile.gettempdir(), 'TestPort.txt'); open(tf, 'w').write('\n'.join(seq) + '\n')
        got = subprocess.run(['mono', exe, mem, tf], capture_output=True, text=True).stdout.split('\n')[:-1]
        if got != want:
            for i, (a, b) in enumerate(zip(want, got)):
                if a != b:
                    print('sequence %d differs at output %d' % (k, i)); print(' want', a[:300]); print(' got ', b[:300])
                    print(' input:', '\n'.join(seq[:40])); return 1
            print('sequence %d: %d lines expected, %d produced' % (k, len(want), len(got))); return 1
        checked += 1; compared += len(want)
    print('identical: %d sequences, %d states compared (%d skipped: the original stopped on its own input checks)' % (checked, compared, skipped))
    return 0

if __name__ == '__main__':
    sys.exit(main())
