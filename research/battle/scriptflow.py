"""Follow a script's control flow from its entry points; jump/gosub tables are read as data (target = table + entry,
in words). Produces an ordered listing with labels, and the routine table of a 'director' script."""
import struct, sys
sys.path.insert(0, __file__.rsplit('/', 1)[0]); import scriptdis
def flow(b, entries, tables=()):
    W = struct.unpack('<%dI' % (len(b) // 4), b[:len(b) // 4 * 4])
    code = {}; data = {}; labels = {}; todo = list(entries); tabs = {}
    def table(a, n_hint=None):
        if a in tabs: return
        t = a // 4; ents = []
        k = 0
        while t + k < len(W):
            v = struct.unpack('<i', struct.pack('<I', W[t + k]))[0]
            tgt = t + v
            if not (-0x4000 < v < 0x4000) or v == 0 or not (0 <= tgt < len(W)) or (t + k) * 4 in code or (k and (t + k) * 4 in labels): break
            if any(t + k == e // 4 for e in [x for x in tabs]): break
            ents.append(tgt * 4); k += 1
            if n_hint and k >= n_hint: break
            # stop when the next word is itself a target (code starts)
            if (t + k) * 4 in [e for e in ents]: break
        tabs[a] = ents
        for i, e in enumerate(ents): data[a + 4 * i] = 'entry %d -> L%05x' % (i, e); labels.setdefault(e, []); todo.append(e)
    while todo:
        a = todo.pop()
        if a in code or a in data or a // 4 >= len(W): continue
        labels.setdefault(a, [])
        for off, txt, tg in scriptdis.decode(W, a // 4):
            if off in code: break
            code[off] = txt
            istab = txt.startswith(('jmp_table', 'gosub_table'))
            for t in tg:
                if isinstance(t, tuple): table(t[1])
                elif istab and t == tg[-1]: table(t)
                else: labels.setdefault(t, []); todo.append(t)
            op = txt.split()[0]
            if op in ('jmp', 'return', 'deallocate', 'rewind', 'jmp_table', 'deallocate_other') or txt.startswith('.word'): break
    return W, code, data, labels, tabs
def listing(b, entries, names=None):
    W, code, data, labels, tabs = flow(b, entries)
    out = []
    for a in sorted(set(code) | set(data)):
        if a in labels or a in tabs:
            nm = (names or {}).get(a)
            out.append('L%05x:%s' % (a, ('  ; ' + nm) if nm else ''))
        out.append('  %05x  %s' % (a, code.get(a) or data.get(a)))
    return '\n'.join(out), tabs
