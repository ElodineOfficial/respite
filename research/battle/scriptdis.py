"""Disassembler for The Legend of Dragoon's script bytecode (the VM in the main program, SCUS 0x80015xxx).
Instruction word: bits 0-7 opcode, 8-15 parameter count, 16-31 the op's own parameter (for `call`, the function number).
Each parameter is one word, top byte = its kind (1 inline value follows; 2 own storage; 5 game variable; 9 an address
in this script; ...); kind 0 and anything from 0x18 up is the word itself, as a value. Offsets are bytes into the script file."""
import struct, json, sys
OPS = {0: 'yield', 1: 'rewind', 2: 'wait', 3: 'wait_cmp', 4: 'wait_cmp0', 5: 'rewind', 6: 'rewind', 7: 'rewind', 8: 'mov',
       9: 'swap_broken', 10: 'memcpy', 11: 'rewind', 12: 'mov0', 13: 'rewind', 14: 'rewind', 15: 'rewind', 16: 'and', 17: 'or',
       18: 'xor', 19: 'andor', 20: 'not', 21: 'shl', 22: 'shr', 24: 'add', 25: 'sub', 26: 'sub_rev', 27: 'incr', 28: 'decr',
       29: 'neg', 30: 'abs', 32: 'mul', 33: 'div', 34: 'div_rev', 35: 'mod', 36: 'mod_rev', 40: 'mul_12', 41: 'div_12',
       42: 'div_12_rev', 43: 'mod', 44: 'mod_rev', 48: 'sqrt', 49: 'rand', 50: 'sin_12', 51: 'cos_12', 52: 'atan2_12', 56: 'call',
       64: 'jmp', 65: 'jmp_cmp', 66: 'jmp_cmp0', 67: 'while', 68: 'jmp_table', 72: 'gosub', 73: 'return', 74: 'gosub_table',
       80: 'deallocate', 82: 'deallocate', 83: 'deallocate_other', 86: 'fork', 87: 'fork_reenter', 88: 'consume', 96: 'debug96',
       97: 'debug97', 98: 'debug98', 99: 'depth'}
CMP = {0: '<=', 1: '<', 2: '==', 3: '!=', 4: '>', 5: '>=', 6: '&', 7: '!&'}
import os
FN = {}
_tsv = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'script_functions.tsv')
if os.path.exists(_tsv):
    for _l in open(_tsv):
        if _l[0].isdigit(): _n, _name = _l.rstrip('\n').split('\t'); FN[int(_n)] = _name

def decode(words, start=0, end=None):
    """Yields (offset, text, targets) linearly from `start` (a word index)."""
    i = start; end = len(words) if end is None else end
    while i < end:
        op0 = i; w = words[i]; i += 1
        opc, n, opp = w & 0xff, (w >> 8) & 0xff, w >> 16
        if opc not in OPS or n > 10:
            yield op0 * 4, '.word 0x%08x' % w, []; continue
        ps = []; tg = []
        for _ in range(n):
            if i >= len(words): break
            p = words[i]; i += 1; t = p >> 24; c0, c1, c2 = p & 0xff, (p >> 8) & 0xff, (p >> 16) & 0xff
            s16 = struct.unpack('<h', struct.pack('<H', p & 0xffff))[0]
            # parameter kinds, as the interpreter decodes them (MAIN 0x80016050-0x80016580). `op` is the word index
            # of the instruction, `nx` the word after the parameter (kinds 1, 0xc, 0x15-0x17 consume it)
            if t == 1: ps.append('%d' % struct.unpack('<i', struct.pack('<I', words[i]))[0] if i < len(words) else '?'); i += 1
            elif t == 2: ps.append('stor[%d]' % c0)
            elif t == 3: ps.append('stor[stor[stor[%d]].%d].%d' % (c0, c1, c2))
            elif t == 4: ps.append('script[stor[%d]].stor[%d+stor[%d]]' % (c0, c1, c2))
            elif t == 5: ps.append('var[%d]' % c0)
            elif t == 6: ps.append('var[%d+stor[%d]]' % (c0, c1))
            elif t == 7: ps.append('var[%d][stor[%d]]' % (c0, c1))
            elif t == 8: ps.append('var[%d+stor[%d]][stor[%d]]' % (c0, c1, c2))
            elif t == 9: a = (op0 + s16) * 4; ps.append('@0x%x' % a); tg.append(a)
            elif t == 0xa: a = (op0 + s16) * 4; ps.append('@0x%x[stor[%d]]' % (a, c2)); tg.append(a)
            elif t == 0xb: a = (op0 + s16) * 4; ps.append('@0x%x+[@0x%x[stor[%d]]]' % (a, a, c2)); tg.append(('table', a))
            elif t == 0xc: a = i * 4; ps.append('@0x%x+[@0x%x[stor[%d]]]+stor[%d]' % (a, a, c0, c1)); i += 1
            elif t == 0xd: ps.append('script[stor[%d]].stor[%d]' % (c0, c1 + c2))
            elif t == 0xe: ps.append('var[%d]' % (c0 + c1))
            elif t == 0xf: ps.append('var[%d][%d]' % (c0, c1))
            elif t == 0x10: ps.append('var[%d+stor[%d]][%d]' % (c0, c1, c2))
            elif t == 0x11: ps.append('var[%d][stor[%d]]' % (c0 + c1, c2))
            elif t == 0x12: ps.append('var[%d][%d]' % (c0 + c1, c2))
            elif t == 0x13: a = (op0 + s16 + c2) * 4; ps.append('@0x%x' % a); tg.append(a)
            elif t == 0x14: a = (op0 + s16) * 4; ps.append('@0x%x+[@0x%x[%d]]' % (a, a, c2)); tg.append(('table', a))
            elif t == 0x15: a = i * 4; ps.append('@0x%x+[@0x%x[stor[%d]]]+%d' % (a, a, c0, c1)); i += 1
            elif t == 0x16: a = i * 4; ps.append('@0x%x+[@0x%x[%d]]+stor[%d]' % (a, a, c0, c1)); i += 1
            elif t == 0x17: a = i * 4; ps.append('@0x%x+[@0x%x[%d]]+%d' % (a, a, c0, c1)); i += 1
            else: ps.append('%d' % struct.unpack('<i', struct.pack('<I', p))[0])
        name = OPS[opc]
        if opc == 56: name = 'call %d %s' % (opp, FN.get(opp, '?'))
        elif opc in (3, 4, 65, 66, 67): name += ' ' + CMP.get(opp, str(opp))
        elif opp: name += ' /%d' % opp
        yield op0 * 4, '%s %s' % (name, ', '.join(ps)), tg

if __name__ == '__main__':
    b = open(sys.argv[1], 'rb').read(); W = struct.unpack('<%dI' % (len(b) // 4), b[:len(b) // 4 * 4])
    s = int(sys.argv[2], 0) // 4 if len(sys.argv) > 2 else 0; e = int(sys.argv[3], 0) // 4 if len(sys.argv) > 3 else None
    for off, txt, tg in decode(W, s, e): print('%05x  %s' % (off, txt))
