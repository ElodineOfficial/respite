"""Whole-program static recompiler for the battle: the game's MIPS machine code -> C#, one method per function.

    python recompile_battle.py DISC.bin OUT_DIR

Reads SCUS_945.86 (MAIN) and the overlays straight from your disc and writes one C# file per module into OUT_DIR
(PsxMain.g.cs, PsxBoot.g.cs, PsxBttl.g.cs, PsxBtld.g.cs, PsxEffe.g.cs, PsxItem.g.cs) plus PsxProgram.g.cs, the
dispatcher that routes a call by address to whichever module is in memory at the time.

Modules, as the game lays memory out:
  MAIN   0x80010000-0x800c6687   the resident program
  BOOT   0x800c6688-0x800e77ff   the rest of MAIN's image: start-up code and data, overwritten by the first overlay
  BTTL   0x800c6688-             slot 1: the battle (SMAP, WMAP, TTLE share the slot outside battles)
  S_BTLD / S_EFFE / S_ITEM       slot 2, 0x800fb778: battle loading / battle effects / menus. They take turns.

A call whose target is in the caller's own module, or in MAIN, or (from an overlay) in BTTL is linked directly. A call
into a slot from code that can't know what's loaded there goes through the dispatcher (Psx.Call), as do jalr.

Translation (same as recompile.py, which this extends):
  - registers live in m.R (uint[32]); HI / LO in m.Hi / m.Lo
  - a branch's delay slot runs after its condition is taken and before the jump; jal / jalr link before it
  - a `jr` through a jump table becomes a switch over that table's entries (both shapes the compiler emits)
  - loads are not delayed (the differential tests against psxcpu.py, which does model the delay, would catch it)
  - syscall / break call m.Syscall / m.Break; calls to 0xa0 / 0xb0 / 0xc0 are BIOS calls, m.Bios
"""
import struct, sys, os
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE); sys.path.insert(0, os.path.join(HERE, '..', '..', 'tools'))
import psxiso, lod
from recompile import s16, target_j, target_b, kind, op_stmt as base_op_stmt, cond, REG

MAIN_BASE, SLOT1, SLOT2, MAIN_END = 0x80010000, 0x800c6688, 0x800fb778, 0x800e7800
ENGINE_STATES = 0x8004dbc0
ENTRY = 0x8002ced8   # MAIN's entry point (the PS-X EXE header inside SCUS_945.86 at 0x810)
SLOT1_MODS = ['BOOT', 'BTTL', 'SMAP', 'WMAP', 'TTLE', 'TEMP']       # 0x800c6688: battle, field, world map, title...
SLOT2_MODS = ['S_BTLD', 'S_EFFE', 'S_ITEM', 'S_INIT', 'S_STRM']     # 0x800fb778
SLOT_OF = dict([(n, 1) for n in SLOT1_MODS] + [(n, 2) for n in SLOT2_MODS] + [('MAIN', 0)])
CLASS = {'MAIN': 'PsxMain', 'BOOT': 'PsxBoot', 'BTTL': 'PsxBttl', 'SMAP': 'PsxSmap', 'WMAP': 'PsxWmap', 'TTLE': 'PsxTtle',
         'TEMP': 'PsxTemp', 'S_BTLD': 'PsxBtld', 'S_EFFE': 'PsxEffe', 'S_ITEM': 'PsxItem', 'S_INIT': 'PsxInit', 'S_STRM': 'PsxStrm'}
BIOS = (0xa0, 0xb0, 0xc0)

class Module:
    def __init__(s, name, base, data):
        s.name, s.base, s.data = name, base, data; s.end = base + len(data)
    def has(s, a): return s.base <= a < s.end
    def word(s, a):
        if not s.has(a) or a > s.end - 4: raise KeyError('%s: 0x%08x outside' % (s.name, a))
        return struct.unpack_from('<I', s.data, a - s.base)[0]

def load_modules(disc_path):
    d = psxiso.Disc(disc_path); files = {n.upper(): (l, sz) for n, l, sz in d.walk()}
    def get(n): l, sz = files[n]; return d.data(l, sz)
    scus = get('/SCUS_945.86'); assert scus[0xa04:0xa08] == b'BPE\x1a', 'not the US Disc 4 SCUS_945.86'
    main = lod.bpe(scus[0xa00:]); assert MAIN_BASE + len(main) == MAIN_END
    cut = SLOT1 - MAIN_BASE
    out = [Module('MAIN', MAIN_BASE, main[:cut]), Module('BOOT', SLOT1, main[cut:])]
    for n in SLOT1_MODS[1:]: out.append(Module(n, SLOT1, lod.unpack(get('/OVL/%s.OV_' % n))))
    for n in SLOT2_MODS: out.append(Module(n, SLOT2, lod.unpack(get('/OVL/%s.OV_' % n))))
    return out

# whose code a module's data can point at: MAIN, itself, and the other slot's overlays (MAIN's: all of them)
def sees(n):
    if n in ('MAIN', 'BOOT'): return ['MAIN'] + SLOT1_MODS + SLOT2_MODS
    return ['MAIN', n] + (SLOT2_MODS if SLOT_OF[n] == 1 else SLOT1_MODS)
# exception handling: runs only as the hardware's interrupt entry, which the host does itself
EXCLUDE = {0x800429e0}

def resolve(mods, caller, t):
    """The module a direct call from `caller` to t lands in, or None if that depends on what's loaded: calls are
    linked directly only within a module and into MAIN."""
    if caller.has(t): return caller
    if mods['MAIN'].has(t): return mods['MAIN']
    return None

# ---------------------------------------------------------------- jump tables
def defs_back(mod, pc, reg, limit=48):
    """Walk back from pc (exclusive) to the instruction that last wrote reg in straight-line code."""
    for k in range(1, limit):
        a = pc - 4 * k
        try: w = mod.word(a)
        except KeyError: return None, None
        op = w >> 26; rt = (w >> 16) & 31; rd = (w >> 11) & 31
        dest = rd if op == 0 else rt if op in (8, 9, 10, 11, 12, 13, 14, 15, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26) else None
        if op == 0 and (w & 0x3f) in (0x08, 0x09, 0x18, 0x19, 0x1a, 0x1b, 0x11, 0x13): dest = (w >> 11) & 31 if (w & 0x3f) == 0x09 else None
        if dest == reg and w != 0: return a, w
    return None, None

def const_of(mod, pc, reg, depth=0, limit=48):
    """reg's value at pc if it's built from lui / addiu / ori, else None."""
    if reg == 0: return 0
    a, w = defs_back(mod, pc, reg, limit)
    if w is None or depth > 4: return None
    op = w >> 26; rs = (w >> 21) & 31
    if op == 15: return (w & 0xffff) << 16
    if op == 9:
        b = const_of(mod, a, rs, depth + 1)
        return None if b is None else (b + s16(w)) & 0xffffffff
    if op == 13:
        b = const_of(mod, a, rs, depth + 1)
        return None if b is None else b | (w & 0xffff)
    return None

def switch_table(mod, pc, fn_lo, fn_hi):
    """Targets of `jr reg` through a table: lw reg, off(rx) where rx = index*4 + base (base from lui[/addiu])."""
    reg = (mod.word(pc) >> 21) & 31
    a, w = defs_back(mod, pc, reg)
    if w is None or w >> 26 != 0x23: raise ValueError('unresolved jr at 0x%08x' % pc)
    rx = (w >> 21) & 31; off = s16(w)
    a2, w2 = defs_back(mod, a, rx)
    base = None
    if w2 is not None and w2 >> 26 == 0 and (w2 & 0x3f) in (0x20, 0x21):
        for r in ((w2 >> 21) & 31, (w2 >> 16) & 31):
            c = const_of(mod, a2, r)
            if c is not None: base = (c + off) & 0xffffffff; break
    if base is None and w2 is not None and w2 >> 26 == 0 and (w2 & 0x3f) in (0x20, 0x21):
        for r in ((w2 >> 21) & 31, (w2 >> 16) & 31):   # a saved register set up once, early in the function
            if r >= 16 and r <= 23:
                c = const_of(mod, a2, r, limit=600)
                if c is not None: base = (c + off) & 0xffffffff; break
    if base is None: raise ValueError('unresolved jr at 0x%08x' % pc)
    n = None
    for k in range(1, 48):   # the bound check: sltiu rX, idx, n
        try: w3 = mod.word(pc - 4 * k)
        except KeyError: break
        if w3 >> 26 == 0x0b: n = w3 & 0xffff; break
    out = []
    i = 0
    while True:
        if n is not None and i >= n: break
        try: t = mod.word(base + 4 * i)
        except KeyError: break
        if n is None and not (fn_lo <= t < fn_hi and t % 4 == 0): break
        out.append(t); i += 1
        if i > 512: raise ValueError('runaway table at 0x%08x' % pc)
    if not out: raise ValueError('empty table at 0x%08x' % pc)
    return out

# ---------------------------------------------------------------- walking
def walk(mods, mod, f, known):
    """The instructions of f; its direct calls [(pc, target)]; its jump tables."""
    insts = {}; calls = set(); todo = [f]; switches = {}
    lo, hi = f - 0x8000, f + 0x8000
    while todo:
        pc = todo.pop()
        while pc not in insts:
            w = mod.word(pc); insts[pc] = w; k = kind(w)
            if k in ('op', 'trap'): op_stmt(pc, w)            # raises on anything that isn't an instruction
            if k in ('branch', 'jal', 'jalr', 'j', 'jr'):
                dw = mod.word(pc + 4); insts[pc + 4] = dw
                if kind(dw) not in ('op', 'trap'): raise ValueError('control flow in a delay slot at 0x%08x' % pc)
                op_stmt(pc + 4, dw)
                if k in ('jal', 'j'):
                    t = target_j(pc, w)
                    if t not in BIOS and not (MAIN_BASE <= t < 0x80120000): raise ValueError('jump outside the program at 0x%08x' % pc)
            if k == 'branch':
                todo.append(target_b(pc, w))
                if w >> 26 == 4 and (w >> 16) & 31 == 0 and (w >> 21) & 31 == 0: break   # b: unconditional
                pc += 8; continue
            if k == 'jal':
                calls.add(target_j(pc, w)); pc += 8; continue
            if k == 'jalr': pc += 8; continue
            if k == 'j':
                t = target_j(pc, w)
                if t in known.get(mod.name, ()) and t != f or not mod.has(t): calls.add(t)
                else: todo.append(t)
                break
            if k == 'jr':
                rs = (w >> 21) & 31
                if rs != 31 and const_of(mod, pc, rs) not in BIOS:
                    ts = switch_table(mod, pc, lo, hi); switches[pc] = ts; todo.extend(ts)
                break
            pc += 4
    return insts, calls, switches

def code_pointers(mod, insts):
    """Code addresses the function builds in a register (lui + addiu / ori): callbacks it hands on."""
    out = set()
    for pc in sorted(insts):
        w = insts[pc]
        if w >> 26 in (9, 13):
            c = const_of(mod, pc + 4, (w >> 16) & 31)
            if c is not None and c % 4 == 0: out.add(c)
    return out

def looks_like_start(m, t):
    try:
        w = m.word(t)
        if w >> 16 == 0x27bd and w & 0x8000: return True       # addiu sp, sp, -n
        for k in (8, 12, 16):
            if m.word(t - k) == 0x03e00008: return all(m.word(t - j) == 0 for j in range(4, k - 4, 4)) or k == 8
    except KeyError: pass
    return False

def discover(mods):
    """Every function of every module: jal targets, callbacks built in code, and pointers in data that land on a
    function start. Returns {module: {entry: (insts, switches, calls)}} and the problems found."""
    funcs = {n: {} for n in mods}; known = {n: set() for n in mods}; problems = []
    seeds = {n: set() for n in mods}; optional = {n: set() for n in mods}
    for m in mods.values():
        n = len(m.data) // 4
        for i in range(n):
            w = struct.unpack_from('<I', m.data, 4 * i)[0]; pc = m.base + 4 * i
            if w >> 26 == 3:   # a jal (or data that reads as one: those must look like a function start)
                t = target_j(pc, w); r = resolve(mods, m, t)
                if r is not None: (seeds if looks_like_start(r, t) else optional)[r.name].add(t)
                else:
                    for o in mods.values():
                        if o.name != m.name and o.has(t) and looks_like_start(o, t): optional[o.name].add(t)
            # data words pointing at a function start: callbacks and tables (optional: a miss is just data)
            if w % 4 == 0 and 0x80010000 <= w < 0x80200000:
                for o in sees(m.name):
                    if mods[o].has(w) and looks_like_start(mods[o], w): optional[o].add(w)
    seeds['MAIN'].add(ENTRY)
    # MAIN's engine states (0x8004dbc0, 16 bytes each: function, overlay file entry, ...): the title, field, battle,
    # world map... Each state's function lives in its overlay.
    M = mods['MAIN']
    for i in range(32):
        a = ENGINE_STATES + 16 * i; fn, ov = M.word(a), M.word(a + 4)
        if fn == 0: break
        n = 'MAIN' if M.has(fn) else 'BOOT'
        if ov:
            sp = M.word(ov + 4); nm = bytes(M.data[sp - M.base: sp - M.base + 16]).split(b'\0')[0].decode()
            n = nm.split('\\')[-1].split('.')[0]
            if M.has(fn): n = 'MAIN'
        seeds[n].add(fn)
    required = {n: set(seeds[n]) for n in mods}
    for n in mods: seeds[n] |= optional[n]; known[n] = set(seeds[n])
    todo = [(n, f) for n in mods for f in sorted(seeds[n])]
    while todo:
        n, f = todo.pop(); m = mods[n]
        if f in funcs[n] or f in EXCLUDE: continue
        try: insts, calls, sw = walk(mods, m, f, known)
        except (KeyError, ValueError) as e:
            if f in required[n]: problems.append((n, f, str(e)))
            funcs[n][f] = None; continue
        funcs[n][f] = (insts, sw, calls)
        for c in calls:
            r = resolve(mods, m, c) if c not in BIOS else None
            if r is not None and c not in funcs[r.name]:
                known[r.name].add(c); todo.append((r.name, c))
        for p in code_pointers(m, insts):   # callbacks it builds: into any module its code can see
            for o in sees(n):
                if mods[o].has(p) and looks_like_start(mods[o], p) and p not in funcs[o]:
                    known[o].add(p); todo.append((o, p))
    for n in funcs:
        for f in [f for f, v in funcs[n].items() if v is None]: del funcs[n][f]
    return funcs, problems

# ---------------------------------------------------------------- code generation
def r(n): return 'R[%d]' % n
def wr(n, expr): return '' if n == 0 else 'R[%d] = %s;' % (n, expr)

def op_stmt(pc, w):
    op = w >> 26; rs = (w >> 21) & 31; rt = (w >> 16) & 31; rd = (w >> 11) & 31; f = w & 0x3f
    if op == 0 and f == 0x0c: return 'm.Syscall(0x%08xu);' % pc
    if op == 0 and f == 0x0d: return 'm.Break(0x%08xu);' % pc
    if op == 16:                                         # COP0: status, cause, EPC (interrupt control)
        if rs == 0: return wr(rt, 'm.Cop0Read(%d)' % rd)
        if rs == 4: return 'm.Cop0Write(%d, %s);' % (rd, r(rt))
        if rs == 16 and f == 0x10: return 'm.Rfe();'
    if op == 8:                                          # addi: as addiu (the game never overflows)
        return base_op_stmt(pc, (w & 0x03ffffff) | (9 << 26))
    if op == 0 and f == 0x20: return base_op_stmt(pc, (w & ~0x3f) | 0x21)
    if op == 0 and f == 0x22: return base_op_stmt(pc, (w & ~0x3f) | 0x23)
    return base_op_stmt(pc, w)

def name(a): return 'F%08x' % a

class Gen:
    def __init__(s, mods, funcs, hooks, dis):
        s.mods, s.funcs, s.hooks, s.dis = mods, funcs, hooks, dis
    def call(s, mod, t):
        if (mod.name, t) in s.hooks: return 'Hle.%s(m);' % s.hooks[(mod.name, t)]
        if t in BIOS: return 'm.Bios(0x%02x);' % t
        r = resolve(s.mods, mod, t)
        if r is not None and (r.name, t) in s.hooks: return 'Hle.%s(m);' % s.hooks[(r.name, t)]
        if r is not None and t in s.funcs[r.name]: return '%s.%s(m);' % (CLASS[r.name], name(t))
        return 'm.CallAt(0x%08xu);' % t
    def function(s, mod, f, insts, switches):
        funcs = s.funcs[mod.name]
        pcs = sorted(insts); labels = set()
        for pc in pcs:
            w = insts[pc]; k = kind(w)
            if k == 'branch': labels.add(target_b(pc, w))
            if k == 'j':
                t = target_j(pc, w)
                if not (t != f and t in funcs) and mod.has(t): labels.add(t)
        for ts in switches.values(): labels.update(ts)
        out = ['    internal static void %s(Psx m) {' % name(f), '        uint[] R = m.R; uint t; if (m.Watch != null) m.Watch(0x%08xu);' % f]
        def line(pc, stmt): return '        %-56s // %08x %s' % (stmt, pc, s.dis(pc, insts[pc]))
        i = 0
        while i < len(pcs):
            pc = pcs[i]; w = insts[pc]; k = kind(w)
            if pc in labels: out.append('    L%08x:' % pc)
            if k in ('op', 'trap'):
                st = op_stmt(pc, w)
                out.append(line(pc, st or ';')); i += 1; continue
            dw = insts.get(pc + 4, 0)
            if kind(dw) not in ('op', 'trap'): raise ValueError('control flow in a delay slot at 0x%08x' % pc)
            dline = line(pc + 4, op_stmt(pc + 4, dw) or ';')
            after = pc + 8
            if k == 'branch':
                out.append(line(pc, 't = (%s) ? 1u : 0u;' % cond(w))); out.append(dline)
                out.append('        if (t != 0) goto L%08x;' % target_b(pc, w))
                if pc + 4 in labels:
                    out.append('        goto L%08x;' % after); out.append('    L%08x:' % (pc + 4)); out.append(dline); labels.add(after)
            elif k == 'jal':
                out.append(line(pc, 'R[31] = 0x%08xu;' % after)); out.append(dline)
                out.append('        ' + s.call(mod, target_j(pc, w)))
            elif k == 'jalr':
                rs = (w >> 21) & 31; rd = (w >> 11) & 31
                out.append(line(pc, 't = %s;%s' % (r(rs), (' R[%d] = 0x%08xu;' % (rd, after)) if rd else '')))
                out.append(dline); out.append('        m.CallAt(t);')
            elif k == 'j':
                t = target_j(pc, w)
                out.append(line(pc, '/* j */')); out.append(dline)
                if (t != f and t in funcs) or not mod.has(t) or (mod.name, t) in s.hooks: out.append('        %s return;' % s.call(mod, t))
                else: out.append('        goto L%08x;' % t)
            elif k == 'jr':
                rs = (w >> 21) & 31
                if rs == 31:
                    out.append(line(pc, '/* jr $ra */')); out.append(dline); out.append('        return;')
                elif pc not in switches:      # a BIOS stub: jr to 0xa0 / 0xb0 / 0xc0
                    c = const_of(mod, pc, rs)
                    out.append(line(pc, '/* jr bios */')); out.append(dline); out.append('        m.Bios(0x%02x); return;' % c)
                else:
                    out.append(line(pc, 't = %s;' % r(rs))); out.append(dline)
                    cases = ' '.join('case 0x%08xu: goto L%08x;' % (a, a) for a in sorted(set(switches[pc])))
                    out.append('        switch (t) { %s default: m.BadJump(t); return; }' % cases)
            i += 1
            if i < len(pcs) and pcs[i] == pc + 4: i += 1
            # straight-line code that runs on past this point without a jump (fallthrough) is next in pcs
            if k in ('j', 'jr') and i < len(pcs) and pcs[i] != after and False: pass
        out.append('    }')
        text = '\n'.join(out)
        for pc in list(labels):
            if 'goto L%08x;' % pc not in text: text = text.replace('    L%08x:\n' % pc, '')
        return dispatch_form(text)

import re
LABEL = re.compile(r'^    L([0-9a-f]{8}):$', re.M)
def dispatch_form(text):
    """Labels and gotos as a loop over a switch: `goto Lx` sets the next block and goes round. Mono's compiler takes
    minutes over a method with a few dozen gotos into loops; this form it compiles at once, and the JIT turns the
    dense block numbers into a jump table."""
    labels = LABEL.findall(text)
    if not labels: return text
    idx = dict((l, i + 1) for i, l in enumerate(labels))
    lines = text.split('\n'); out = []
    head = 2   # the signature and the register line
    out += lines[:head]
    out.append('        int pc = 0;')
    out.append('        for (;;) switch (pc) {')
    out.append('        case 0:')
    for ln in lines[head:-1]:
        mm = LABEL.match(ln)
        if mm:
            n = idx[mm.group(1)]
            out.append('        pc = %d; continue;' % n)
            out.append('        case %d: m.Poll();' % n); continue
        out.append(re.sub(r'goto L([0-9a-f]{8});', lambda g: '{ pc = %d; continue; }' % idx[g.group(1)], ln))
    out.append('        return;')
    out.append('        default: m.BadJump((uint)pc); return;')
    out.append('        }')
    out.append(lines[-1])
    text = '\n'.join(out)
    # jump tables: the switch over addresses now picks the block
    return text

def make_dis():
    import capstone
    md = capstone.Cs(capstone.CS_ARCH_MIPS, capstone.CS_MODE_MIPS32 + capstone.CS_MODE_LITTLE_ENDIAN)
    def dis(pc, w):
        if w >> 26 == 18:
            sub = (w >> 21) & 31
            if w & 0x02000000: return 'cop2 0x%07x' % (w & 0x1ffffff)
            return ['mfc2', '?', 'cfc2', '?', 'mtc2', '?', 'ctc2'][sub] + ' $%s, $%d' % (REG[(w >> 16) & 31], (w >> 11) & 31)
        if w >> 26 in (0x32, 0x3a):
            return '%s $%d, %d($%s)' % ('lwc2' if w >> 26 == 0x32 else 'swc2', (w >> 16) & 31, s16(w), REG[(w >> 21) & 31])
        ins = list(md.disasm(struct.pack('<I', w), pc))
        return ('%s %s' % (ins[0].mnemonic, ins[0].op_str)).strip() if ins else '.word 0x%08x' % w
    return dis

def load_hooks():
    """HLE: (module, address) -> C# method in class Hle, from hle.tsv (module, address, name, why)."""
    out = {}
    p = os.path.join(HERE, 'hle.tsv')
    if os.path.exists(p):
        for l in open(p):
            if l.strip() and not l.startswith('#'):
                mod, a, n = l.rstrip('\n').split('\t')[:3]; out[(mod, int(a, 16))] = n
    return out

def generate(mods, funcs, out_dir):
    hooks = load_hooks(); g = Gen(mods, funcs, hooks, make_dis())
    os.makedirs(out_dir, exist_ok=True)
    total = 0
    for n, m in mods.items():
        fs = funcs[n]; cls = CLASS[n]
        L = ['// Generated by research/battle/recompile_battle.py from the game\'s own machine code (US Disc 4, %s).' % n,
             '// Do not edit: regenerate. Each line is one original instruction; the comment shows its address and text.',
             '// %d functions, %d instructions.' % (len(fs), sum(len(v[0]) for v in fs.values())),
             '#pragma warning disable 0164, 0162, 0168, 0219',
             'internal static partial class %s {' % cls,
             '    internal static bool Run(Psx m, uint a) {', '        switch (a) {']
        for f in sorted(fs): L.append('            case 0x%08xu: %s(m); return true;' % (f, name(f)))
        L += ['            default: return false;', '        }', '    }']
        for f in sorted(fs):
            L.append(g.function(m, f, fs[f][0], fs[f][1]))
        L.append('}')
        open(os.path.join(out_dir, cls + '.g.cs'), 'w').write('\n'.join(L) + '\n')
        total += len(fs)
    # the routing table: each overlay's slot, and four of its function entries' first instructions, which tell it
    # apart once it's loaded (code, unlike data, doesn't change)
    L = ['// Generated by research/battle/recompile_battle.py: the overlays of each slot and how to recognise them in memory.',
         'internal static partial class PsxModules {']
    for slot, names in ((1, SLOT1_MODS), (2, SLOT2_MODS)):
        L.append('    internal static readonly Mod[] Slot%d = {' % slot)
        sigs = []
        for n in names:
            m = mods[n]; fs = sorted(funcs[n]); pick = [fs[len(fs) * k // 4] for k in range(4)]
            words = [(a, m.word(a)) for a in pick]
            words = [(a, w if True else 0) for a, w in words]
            # two more words per entry, so a common prologue can't match by accident
            sig = [(a + 4 * j, m.word(a + 4 * j)) for a in pick for j in range(3)]
            sigs.append(sig)
            L.append('        new Mod("%s", %s.Run, new uint[] { %s }, new uint[] { %s }),' % (
                n, CLASS[n], ', '.join('0x%08xu' % a for a, _ in sig), ', '.join('0x%08xu' % w for _, w in sig)))
        L.append('    };')
        for i, n in enumerate(names):   # no other overlay of the slot may match this one's signature
            for k, o in enumerate(names):
                if k != i:
                    try: same = all(mods[o].word(a) == w for a, w in sigs[i])
                    except KeyError: same = False
                    assert not same, (n, o)
    L.append('}')
    open(os.path.join(out_dir, 'PsxModules.g.cs'), 'w').write('\n'.join(L) + '\n')
    return total

def main():
    disc, out_dir = sys.argv[1], sys.argv[2]
    mods = {m.name: m for m in load_modules(disc)}
    funcs, problems = discover(mods)
    for n in mods:
        print('%-7s functions %5d  instructions %6d' % (n, len(funcs[n]), sum(len(v[0]) for v in funcs[n].values())))
    print('problems', len(problems))
    import collections
    print(collections.Counter((n, e.split(' at ')[0].split(':')[0]) for n, f, e in problems).most_common(12))
    for p in problems[:30]: print('  %s 0x%08x %s' % p)
    if problems: sys.exit(1)
    print('generated', generate(mods, funcs, out_dir), 'functions')

if __name__ == '__main__':
    main()
