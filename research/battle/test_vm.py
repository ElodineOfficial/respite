"""Differential test of the script VM port: the camera script (DRGN1 401) run by the original interpreter, camera
and battle functions in the emulator (vmref.py), against app/ScriptVm.cs + app/BattleScripts.cs + the recompiled
camera. Every camera routine that does something gets requested, with combatants placed and moving; after every
frame the camera struct, lens, view matrix, the camera script's storage and resume point and the variables it writes
must be identical.

    python test_vm.py CODE_DIR BATTLECODE.bin [SEQUENCES] [SEED]
"""
import os, random, struct, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); APP = os.path.join(HERE, '..', '..', 'app')
sys.path.insert(0, HERE)
from vmref import VmRef
from psxcpu import Unimplemented, s32

def routines(cam):
    out = []
    for n in range(237):
        v = struct.unpack_from('<i', cam, 0x9764 + 4 * n)[0]; a = 0x9764 + 4 * v
        if struct.unpack_from('<I', cam, a)[0] & 0xff != 73: out.append(n)   # 73: an empty routine (return)
    return out

def sequences(count, seed, cams):
    r = random.Random(seed); out = []
    for _ in range(count):
        bents = list(range(9, 9 + r.randrange(2, 6)))
        seq = ['reset']
        for b in bents:
            stats = {63: r.randrange(0, 8), 64: r.randrange(-20, 21), 65: r.randrange(-20, 21), 2: r.randrange(0, 60000), 5: r.randrange(0, 300),
                     53: r.choice([0, 16, 0x7fff & r.randrange(0, 0x7fff)])}
            joints = [(r.randrange(-300, 300), r.randrange(-1500, 0), r.randrange(-300, 300)) for _ in range(r.randrange(1, 12))]
            seq.append('bent %d %d %d %d s=%s j=%s i=%d' % (b, r.randrange(-6000, 6000), r.randrange(-300, 1), r.randrange(-4000, 4000),
                       ','.join('%d:%d' % kv for kv in stats.items()), ';'.join('%d,%d,%d' % j for j in joints), r.choice([0, 2, 3, 7, 8, 254, 45])))
        monsters = [b for b in bents if r.random() < 0.5] or [bents[-1]]
        def setvars():
            v = ['var 59 0 %d' % r.choice(bents), 'var 80 0 %d' % r.choice(bents), 'var 81 0 %d' % r.choice(bents),
                 'var 90 0 %d' % r.randrange(4), 'var 51 0 %d' % len(monsters), 'var 53 0 %d' % len(monsters), 'var 54 0 %d' % r.randrange(8, 24)]
            v += ['var 46 %d %d' % (k, r.randrange(0, 24)) for k in range(8)]
            v += ['var 50 %d %d' % (k, m) for k, m in enumerate(monsters)] + ['var 52 %d %d' % (k, m) for k, m in enumerate(monsters)]
            return v
        seq += setvars()
        for _ in range(r.randrange(2, 6)):
            seq.append('var 44 0 %d' % r.choice(cams))
            for _ in range(r.randrange(10, 90)):
                if r.random() < 0.1:
                    b = r.choice(bents); seq.append('move %d %d %d %d' % (b, r.randrange(-6000, 6000), r.randrange(-300, 1), r.randrange(-4000, 4000)))
                seq.append('frame')
            if r.random() < 0.5: seq += setvars()
        out.append(seq)
    return out

def reference(code_dir, cam, slots, seq):
    lines = []; ref = None
    for l in seq:
        t = l.split()
        try:
            if t[0] == 'reset': ref = VmRef(code_dir, cam, slots)
            elif t[0] == 'bent':
                stats = {int(a): int(b) for a, b in (kv.split(':') for kv in t[5][2:].split(',') if kv)}
                joints = [tuple(map(int, j.split(','))) for j in t[6][2:].split(';') if j]
                ref.add_bent(int(t[1]), [int(t[2]), int(t[3]), int(t[4])], stats, joints, int(t[7][2:]))
            elif t[0] == 'move': ref.move_bent(int(t[1]), [int(t[2]), int(t[3]), int(t[4])])
            elif t[0] == 'var': ref.var_set(int(t[1]), int(t[3]), int(t[2]))
            elif t[0] == 'frame':
                ref.frame(); c = ref.cpu
                cam_b = c.bytes(0x800c67f0, 0x124).hex(); h = s32(c.gte.read_c(26)); view = c.bytes(0x800c3528, 0x20).hex()
                vs = ' '.join(str(ref.var_get(n)) for n in (44, 58, 85, 87, 88, 89))
                stor, at = ref.camera_script_state()
                lines.append('cam %s h %d view %s vars %s stor %s at %d' % (cam_b, h, view, vs, ' '.join(map(str, stor)), at))
        except (Unimplemented, NotImplementedError, KeyError) as e:
            return lines, str(e)
    return lines, None

def main():
    code_dir, bcode = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 50; seed = int(sys.argv[4]) if len(sys.argv) > 4 else 1
    cam = open(os.path.join(code_dir, 'camera_script.bin'), 'rb').read()
    slots = os.path.join(HERE, 'function_slots.json')
    exe = os.path.join(tempfile.gettempdir(), 'TestVm.exe')
    whole = os.environ.get('WHOLE')   # a folder of recompile_battle.py's output: test the whole program instead
    extra = ['-define:WHOLE', '-nowarn:0164,0162,0168,0219,0649', os.path.join(HERE, 'runtime', 'PsxProgram.cs')] + sorted(
        os.path.join(whole, f) for f in os.listdir(whole) if f.endswith('.g.cs')) if whole else []
    subprocess.check_call(['mcs', '-nologo', '-optimize+', '-out:' + exe] + [os.path.join(APP, f) for f in ('Psx.cs', 'PsxCode.g.cs', 'ScriptVm.cs', 'BattleScripts.cs')] + [os.path.join(HERE, 'TestVm.cs')] + extra)
    cams = routines(cam); ok = skipped = compared = 0; missing = set()
    for k, seq in enumerate(sequences(count, seed, cams)):
        want, err = reference(code_dir, cam, slots, seq)
        tf = os.path.join(tempfile.gettempdir(), 'TestVm.txt'); open(tf, 'w').write('\n'.join(seq) + '\n')
        got = subprocess.run(['mono', exe, bcode, tf], capture_output=True, text=True).stdout.split('\n')[:-1]
        if got and got[-1].startswith('missing'): missing.update(got[-1].split()[1:]); got = got[:-1]
        if err:   # the original stopped (outside what the test models): compare up to there
            got = got[:len(want)]; skipped += 1
        if got != want:
            for i, (a, b) in enumerate(zip(want, got)):
                if a != b:
                    print('sequence %d differs at frame %d' % (k, i))
                    wa, ga = a.split(), b.split()
                    for j, (x, y) in enumerate(zip(wa, ga)):
                        if x != y: print('  field %d: want %s got %s' % (j, x[:120], y[:120]))
                    print('  requests:', [l for l in seq if l.startswith('var 44')]); return 1
            print('sequence %d: %d frames expected, %d produced (%s)' % (k, len(want), len(got), got[len(want)] if len(got) > len(want) else '')); return 1
        ok += 1; compared += len(want)
    print('identical: %d sequences, %d frames (%d cut short where the original left the modelled battle)%s' % (
        ok, compared, skipped, ('; functions the port lacks: ' + ' '.join(sorted(missing, key=int))) if missing else ''))
    return 0

if __name__ == '__main__':
    sys.exit(main())
