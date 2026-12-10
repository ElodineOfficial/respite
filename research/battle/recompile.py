"""Static recompiler: the game's MIPS machine code -> C#, one method per original function.

    python recompile.py CODE_DIR OUT.cs

CODE_DIR holds MAIN.bin and BTTL.bin (extract_battle_code.py). It translates the battle camera, every function the
camera can reach, and the 19 camera script calls, into `PsxCode` methods that run on `Psx` (app/Psx.cs: registers,
memory, GTE). Each C# line carries the original address and instruction, so the port reads against the disc.

How MIPS maps onto C#:
  - registers live in m.R (uint[32]); HI / LO in m.Hi / m.Lo
  - a branch's delay slot runs after its condition is taken and before the jump, as on the R3000
  - jal / jalr call the target's method (or a hook, for the few routines that are replaced: see HOOKS); jr $ra returns
  - a `jr` through a jump table becomes a switch over that table's entries
  - loads are not delayed: compiled code never relies on the load delay, and the frame-by-frame comparison with
    the emulated original (psxcpu.py) would catch it if any did
"""
import struct, sys, os

SLOT1, MAIN_BASE = 0x800c6688, 0x80010000
CALL_TABLE = 0x800e7048           # MAIN boot data: the 19 camera script calls (slots 32-50)
TABLES = [(0x800fabbc, 128)]     # BTTL: every camera dispatch table, one block of 128 pointers (0x800fabbc-0x800fadbb)
ENTRIES = [0x800d8f10, 0x800dabec, 0x800dd02c]  # the per-frame update; reset (BTTL 0x800c76a0 calls it as a battle starts)
HOOKS = {0x8002d210: 'BiosAbs'}      # MAIN: BIOS A(0x0e), abs()
REG = ['zero', 'at', 'v0', 'v1', 'a0', 'a1', 'a2', 'a3', 't0', 't1', 't2', 't3', 't4', 't5', 't6', 't7',
       's0', 's1', 's2', 's3', 's4', 's5', 's6', 's7', 't8', 't9', 'k0', 'k1', 'gp', 'sp', 'fp', 'ra']

class Image:
    def __init__(s, main, bttl): s.main, s.bttl = main, bttl
    def word(s, a):
        if SLOT1 <= a < SLOT1 + len(s.bttl): return struct.unpack_from('<I', s.bttl, a - SLOT1)[0]
        return struct.unpack_from('<I', s.main, a - MAIN_BASE)[0]
    def main_word(s, a): return struct.unpack_from('<I', s.main, a - MAIN_BASE)[0]   # MAIN's own boot data

def s16(v): v &= 0xffff; return v - 0x10000 if v & 0x8000 else v

def target_j(pc, w): return ((pc + 4) & 0xf0000000) | ((w & 0x3ffffff) << 2)
def target_b(pc, w): return (pc + 4 + (s16(w) << 2)) & 0xffffffff

def kind(w):
    op = w >> 26; f = w & 0x3f
    if op == 0 and f == 0x08: return 'jr'
    if op == 0 and f == 0x09: return 'jalr'
    if op == 0 and f in (0x0c, 0x0d): return 'trap'
    if op == 2: return 'j'
    if op == 3: return 'jal'
    if op in (4, 5, 6, 7) or op == 1: return 'branch'
    return 'op'

def switch_table(img, pc):
    """A `jr reg` after `lui at,hi / addu at,at,idx / lw reg,lo(at)` with an `sltiu` bound: the table's targets."""
    reg = (img.word(pc) >> 21) & 31; base = None; n = None
    for k in range(1, 12):
        w = img.word(pc - 4 * k)
        if w >> 26 == 0x23 and (w >> 16) & 31 == reg and (w >> 21) & 31 == 1 and base is None:
            lo = s16(w)
            for k2 in range(k + 1, k + 6):
                w2 = img.word(pc - 4 * k2)
                if w2 >> 26 == 0x0f and (w2 >> 16) & 31 == 1: base = ((w2 & 0xffff) << 16) + lo; break
        if w >> 26 == 0x0b and n is None: n = w & 0xffff
    if base is None or n is None: raise ValueError('unresolved jr at 0x%08x' % pc)
    return [img.word(base + 4 * i) for i in range(n)]

def function_entries(img):
    ents = set(ENTRIES)
    for i in range(19): ents.add(img.main_word(CALL_TABLE + 4 * i))
    for a, n in TABLES:
        for i in range(n): ents.add(img.word(a + 4 * i))
    return ents

def walk(img, f, known):
    """The instructions of function f, following its own branches; jal / jalr / tail-j targets are collected."""
    insts = {}; calls = set(); todo = [f]; switches = {}
    while todo:
        pc = todo.pop()
        while pc not in insts:
            w = img.word(pc); insts[pc] = w; k = kind(w)
            if k == 'branch':
                insts[pc + 4] = img.word(pc + 4); todo.append(target_b(pc, w)); pc += 8; continue
            if k == 'jal':
                insts[pc + 4] = img.word(pc + 4); calls.add(target_j(pc, w)); pc += 8; continue
            if k == 'jalr':
                insts[pc + 4] = img.word(pc + 4); pc += 8; continue
            if k == 'j':
                t = target_j(pc, w); insts[pc + 4] = img.word(pc + 4)
                if t in known and t != f: calls.add(t)
                else: todo.append(t)
                break
            if k == 'jr':
                insts[pc + 4] = img.word(pc + 4)
                if (w >> 21) & 31 != 31:
                    ts = switch_table(img, pc); switches[pc] = ts; todo.extend(ts)
                break
            pc += 4
    return insts, calls, switches

def closure(img):
    known = function_entries(img) | set(HOOKS)
    funcs = {}; todo = sorted(function_entries(img))
    while todo:
        f = todo.pop()
        if f in funcs or f in HOOKS: continue
        insts, calls, sw = walk(img, f, known)
        funcs[f] = (insts, sw)
        for c in calls:
            known.add(c)
            if c not in funcs and c not in HOOKS: todo.append(c)
    return funcs

# ---------------------------------------------------------------- code generation
def r(n): return 'R[%d]' % n
def wr(n, expr): return '' if n == 0 else 'R[%d] = %s;' % (n, expr)

def op_stmt(pc, w):
    """C# for a non-control-flow instruction."""
    op = w >> 26; rs = (w >> 21) & 31; rt = (w >> 16) & 31; rd = (w >> 11) & 31; sa = (w >> 6) & 31; f = w & 0x3f
    imm = w & 0xffff; si = s16(w)
    ea = '%s + 0x%08xu' % (r(rs), si & 0xffffffff) if si else r(rs)
    if w == 0: return ''
    if op == 0:
        A, B = r(rs), r(rt)
        if f == 0x00: return wr(rd, '%s << %d' % (B, sa))
        if f == 0x02: return wr(rd, '%s >> %d' % (B, sa))
        if f == 0x03: return wr(rd, '(uint)((int)%s >> %d)' % (B, sa))
        if f == 0x04: return wr(rd, '%s << (int)(%s & 31)' % (B, A))
        if f == 0x06: return wr(rd, '%s >> (int)(%s & 31)' % (B, A))
        if f == 0x07: return wr(rd, '(uint)((int)%s >> (int)(%s & 31))' % (B, A))
        if f == 0x10: return wr(rd, 'm.Hi')
        if f == 0x11: return 'm.Hi = %s;' % A
        if f == 0x12: return wr(rd, 'm.Lo')
        if f == 0x13: return 'm.Lo = %s;' % A
        if f == 0x18: return 'm.Mult(%s, %s);' % (A, B)
        if f == 0x19: return 'm.Multu(%s, %s);' % (A, B)
        if f == 0x1a: return 'm.Div(%s, %s);' % (A, B)
        if f == 0x1b: return 'm.Divu(%s, %s);' % (A, B)
        if f in (0x20, 0x21): return wr(rd, '%s + %s' % (A, B))
        if f in (0x22, 0x23): return wr(rd, '%s - %s' % (A, B))
        if f == 0x24: return wr(rd, '%s & %s' % (A, B))
        if f == 0x25: return wr(rd, '%s | %s' % (A, B))
        if f == 0x26: return wr(rd, '%s ^ %s' % (A, B))
        if f == 0x27: return wr(rd, '~(%s | %s)' % (A, B))
        if f == 0x2a: return wr(rd, '(int)%s < (int)%s ? 1u : 0u' % (A, B))
        if f == 0x2b: return wr(rd, '%s < %s ? 1u : 0u' % (A, B))
        if f in (0x0c, 0x0d): return 'm.Trap(0x%08xu);' % pc
    if op in (8, 9): return wr(rt, '%s + 0x%08xu' % (r(rs), si & 0xffffffff) if si else r(rs))
    if op == 10: return wr(rt, '(int)%s < %d ? 1u : 0u' % (r(rs), si))
    if op == 11: return wr(rt, '%s < 0x%08xu ? 1u : 0u' % (r(rs), si & 0xffffffff))
    if op == 12: return wr(rt, '%s & 0x%xu' % (r(rs), imm))
    if op == 13: return wr(rt, '%s | 0x%xu' % (r(rs), imm))
    if op == 14: return wr(rt, '%s ^ 0x%xu' % (r(rs), imm))
    if op == 15: return wr(rt, '0x%08xu' % (imm << 16))
    if op == 16: return wr(rt, '0') if rs == 0 else ''           # COP0: status / cache control, not used here
    if op == 18:
        if w & 0x02000000: return 'm.Gte.Command(0x%08xu);' % w
        if rs == 0: return wr(rt, 'm.Gte.ReadData(%d)' % rd)
        if rs == 2: return wr(rt, 'm.Gte.ReadControl(%d)' % rd)
        if rs == 4: return 'm.Gte.WriteData(%d, %s);' % (rd, r(rt))
        if rs == 6: return 'm.Gte.WriteControl(%d, %s);' % (rd, r(rt))
    if op == 0x20: return wr(rt, '(uint)(sbyte)m.Read8(%s)' % ea)
    if op == 0x21: return wr(rt, '(uint)(short)m.Read16(%s)' % ea)
    if op == 0x22: return wr(rt, 'm.Lwl(%s, %s)' % (ea, r(rt)))
    if op == 0x23: return wr(rt, 'm.Read32(%s)' % ea)
    if op == 0x24: return wr(rt, 'm.Read8(%s)' % ea)
    if op == 0x25: return wr(rt, 'm.Read16(%s)' % ea)
    if op == 0x26: return wr(rt, 'm.Lwr(%s, %s)' % (ea, r(rt)))
    if op == 0x28: return 'm.Write8(%s, %s);' % (ea, r(rt))
    if op == 0x29: return 'm.Write16(%s, %s);' % (ea, r(rt))
    if op == 0x2a: return 'm.Swl(%s, %s);' % (ea, r(rt))
    if op == 0x2b: return 'm.Write32(%s, %s);' % (ea, r(rt))
    if op == 0x2e: return 'm.Swr(%s, %s);' % (ea, r(rt))
    if op == 0x32: return 'm.Gte.WriteData(%d, m.Read32(%s));' % (rt, ea)
    if op == 0x3a: return 'm.Write32(%s, m.Gte.ReadData(%d));' % (ea, rt)
    raise ValueError('cannot translate 0x%08x at 0x%08x' % (w, pc))

def cond(w):
    op = w >> 26; rs = (w >> 21) & 31; rt = (w >> 16) & 31
    if op == 4: return '%s == %s' % (r(rs), r(rt))
    if op == 5: return '%s != %s' % (r(rs), r(rt))
    if op == 6: return '(int)%s <= 0' % r(rs)
    if op == 7: return '(int)%s > 0' % r(rs)
    if op == 1:
        if rt & 1: return '(int)%s >= 0' % r(rs)
        return '(int)%s < 0' % r(rs)
    raise ValueError

def name(a): return 'F%08x' % a

def gen_function(img, f, insts, switches, funcs, dis, comments):
    pcs = sorted(insts)
    labels = set()
    for pc in pcs:
        w = insts[pc]; k = kind(w)
        if k == 'branch': labels.add(target_b(pc, w))
        if k == 'j' and target_j(pc, w) not in funcs and target_j(pc, w) not in HOOKS: labels.add(target_j(pc, w))
    for ts in switches.values(): labels.update(ts)
    delay = set(pc + 4 for pc in pcs if kind(insts[pc]) in ('branch', 'jal', 'jalr', 'j', 'jr'))
    out = ['    // 0x%08x%s' % (f, ('  ' + comments[f]) if f in comments else ''),
           '    internal static void %s(Psx m) {' % name(f), '        uint[] R = m.R; uint t;']
    def line(pc, stmt):
        return '        %-60s // %08x  %s' % (stmt, pc, dis(pc, insts[pc]))
    def call(t):
        if t in HOOKS: return 'm.%s();' % HOOKS[t]
        if t in funcs: return '%s(m);' % name(t)
        raise ValueError('call to unknown 0x%08x' % t)
    i = 0; prev_end = None
    while i < len(pcs):
        pc = pcs[i]; w = insts[pc]; k = kind(w)
        if prev_end is not None and pc != prev_end:
            out.append('        // (gap)')
        if pc in labels: out.append('    L%08x:' % pc)
        if pc in delay and not (i > 0 and pcs[i - 1] == pc - 4 and kind(insts[pc - 4]) in ('branch', 'jal', 'jalr', 'j', 'jr')):
            pass
        if k == 'op' or k == 'trap':
            s = op_stmt(pc, w) if k == 'op' else 'm.Trap(0x%08xu);' % pc
            if s: out.append(line(pc, s))
            elif w == 0: out.append(line(pc, ';'))
            prev_end = pc + 4; i += 1; continue
        # control flow with its delay slot
        dw = insts.get(pc + 4, 0); ds = op_stmt(pc + 4, dw) if kind(dw) in ('op', 'trap') else None
        if ds is None: raise ValueError('control flow in a delay slot at 0x%08x' % pc)
        dline = line(pc + 4, ds or ';')
        after = pc + 8
        if k == 'branch':
            out.append(line(pc, 't = (%s) ? 1u : 0u;' % cond(w))); out.append(dline)
            out.append('        if (t != 0) goto L%08x;' % target_b(pc, w))
            if pc + 4 in labels:   # someone jumps straight to the delay slot: give it its own copy
                out.append('        goto L%08x;' % after); out.append('    L%08x:' % (pc + 4)); out.append(dline)
                labels.add(after)
        elif k == 'jal':   # the link is written at the jump, before the delay slot runs (as the hardware does)
            out.append(line(pc, 'R[31] = 0x%08xu;' % after)); out.append(dline)
            out.append('        %s' % call(target_j(pc, w)))
        elif k == 'jalr':
            rs = (w >> 21) & 31; rd = (w >> 11) & 31
            out.append(line(pc, 't = %s;%s' % (r(rs), (' R[%d] = 0x%08xu;' % (rd, after)) if rd else '')))
            out.append(dline); out.append('        m.CallIndirect(t);')
        elif k == 'j':
            t = target_j(pc, w)
            out.append(line(pc, '/* j */')); out.append(dline)
            if t in funcs or t in HOOKS: out.append('        %s return;' % call(t))
            else: out.append('        goto L%08x;' % t)
        elif k == 'jr':
            rs = (w >> 21) & 31
            if rs == 31:
                out.append(line(pc, '/* jr $ra */')); out.append(dline); out.append('        return;')
            else:
                out.append(line(pc, 't = %s;' % r(rs))); out.append(dline)
                cases = ' '.join('case 0x%08xu: goto L%08x;' % (a, a) for a in sorted(set(switches[pc])))
                out.append('        switch (t) { %s default: m.BadJump(t); return; }' % cases)
        prev_end = after
        i += 1
        if i < len(pcs) and pcs[i] == pc + 4: i += 1     # the delay slot was emitted with its branch
    out.append('    }')
    # a label C# would see as unreachable-only is fine; unused labels are warnings, so drop those never targeted
    text = '\n'.join(out)
    for pc in list(labels):
        if 'goto L%08x;' % pc not in text: text = text.replace('    L%08x:\n' % pc, '')
    return text

def main():
    code_dir, out_path = sys.argv[1], sys.argv[2]
    main_b = open(os.path.join(code_dir, 'MAIN.bin'), 'rb').read(); bttl = open(os.path.join(code_dir, 'BTTL.bin'), 'rb').read()
    img = Image(main_b, bttl)
    funcs = closure(img)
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
    names = {}
    sym = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'camera_names.tsv')
    if os.path.exists(sym):
        for l in open(sym):
            if l.startswith('0x'): a, n = l.rstrip('\n').split('\t')[:2]; names[int(a, 16)] = n
    calls = [img.main_word(CALL_TABLE + 4 * i) for i in range(19)]
    parts = ['// Generated by research/battle/recompile.py from the game\'s own machine code (US Disc 4: MAIN and BTTL).',
             '// Do not edit: regenerate. Each line is one original instruction; the comment shows its address and text.',
             '// %d functions, %d instructions.' % (len(funcs), sum(len(v[0]) for v in funcs.values())),
             '#pragma warning disable 0164, 0162, 0168, 0219',
             'internal static partial class PsxCode {',
             '    // the 19 camera script calls, as the game numbers them (script function slots 32-50)',
             '    internal static readonly uint[] CameraCalls = { %s };' % ', '.join('0x%08xu' % c for c in calls),
             '    internal static bool Has(uint a) { switch (a) { %s return true; default: return false; } }' % ' '.join('case 0x%08xu:' % f for f in sorted(funcs)),
             '    internal static void Run(Psx m, uint a) {',
             '        switch (a) {']
    for f in sorted(funcs): parts.append('            case 0x%08xu: %s(m); return;' % (f, name(f)))
    parts += ['            default: m.BadJump(a); return;', '        }', '    }']
    for f in sorted(funcs):
        parts.append(gen_function(img, f, funcs[f][0], funcs[f][1], funcs, dis, names))
    parts.append('}')
    open(out_path, 'w').write('\n'.join(parts) + '\n')
    print('functions', len(funcs), 'instructions', sum(len(v[0]) for v in funcs.values()))

if __name__ == '__main__':
    main()
