"""Minimal 7z extractor using Python's built-in lzma (LZMA/LZMA2, optional BCJ/Delta).
Usage: python sevenz.py ARCHIVE OUTDIR
"""
import lzma, struct, sys, os, zlib

class R:
    def __init__(s, b): s.b = b; s.p = 0
    def byte(s): v = s.b[s.p]; s.p += 1; return v
    def bytes(s, n): v = s.b[s.p:s.p+n]; s.p += n; return v
    def num(s):
        first = s.byte(); mask = 0x80; val = 0
        for i in range(8):
            if first & mask == 0:
                hi = first & (mask - 1)
                return val | (hi << (8 * i))
            val |= s.byte() << (8 * i); mask >>= 1
        return val
    def u32(s): return struct.unpack('<I', s.bytes(4))[0]
    def bits(s, n):
        out = []; b = 0; m = 0
        for _ in range(n):
            if m == 0: b = s.byte(); m = 0x80
            out.append(bool(b & m)); m >>= 1
        return out
    def defined(s, n):
        allv = s.byte()
        return [True]*n if allv else s.bits(n)

def read_pack_info(r):
    pack_pos = r.num(); n = r.num(); sizes = []
    while True:
        t = r.byte()
        if t == 0: break
        if t == 9: sizes = [r.num() for _ in range(n)]
        elif t == 10:
            d = r.defined(n); [r.u32() for x in d if x]
    return pack_pos, sizes

def read_folder(r):
    nc = r.num(); coders = []; tot_out = 0; tot_in = 0
    for _ in range(nc):
        flag = r.byte(); idsize = flag & 0xF; cid = r.bytes(idsize)
        if flag & 0x10: ni = r.num(); no = r.num()
        else: ni = no = 1
        props = r.bytes(r.num()) if flag & 0x20 else b''
        coders.append(dict(id=cid, props=props, ni=ni, no=no)); tot_out += no; tot_in += ni
    bonds = [(r.num(), r.num()) for _ in range(tot_out - 1)]
    npacked = tot_in - len(bonds)
    packed = [r.num() for _ in range(npacked)] if npacked > 1 else None
    return dict(coders=coders, bonds=bonds, packed=packed, tot_out=tot_out)

def read_unpack_info(r):
    assert r.byte() == 11
    nf = r.num(); assert r.byte() == 0
    folders = [read_folder(r) for _ in range(nf)]
    assert r.byte() == 12
    for f in folders: f['sizes'] = [r.num() for _ in range(f['tot_out'])]
    t = r.byte()
    if t == 10:
        d = r.defined(nf); [r.u32() for x in d if x]; t = r.byte()
    assert t == 0
    return folders

def read_substreams(r, folders):
    nums = [1]*len(folders); sizes = []
    t = r.byte()
    if t == 13:
        nums = [r.num() for _ in folders]; t = r.byte()
    for i, f in enumerate(folders):
        total = unpack_size(f)
        if nums[i] == 0: continue
        acc = 0
        if t == 9:
            for _ in range(nums[i] - 1):
                v = r.num(); sizes.append(v); acc += v
        sizes.append(total - acc)
    if t == 9: t = r.byte()
    while t != 0:
        if t == 10:
            n = sum(nums)  # approximate: digests for streams w/o known crc
            d = r.defined(n); [r.u32() for x in d if x]
        t = r.byte()
    return nums, sizes

def unpack_size(f):
    bound_out = {o for _, o in f['bonds']}
    for i in range(f['tot_out']):
        if i not in bound_out: return f['sizes'][i]

def read_streams_info(r):
    pack = None; folders = []; sub = None
    while True:
        t = r.byte()
        if t == 0: break
        if t == 6: pack = read_pack_info(r)
        elif t == 7: folders = read_unpack_info(r)
        elif t == 8: sub = read_substreams(r, folders)
    if sub is None: sub = ([1]*len(folders), [unpack_size(f) for f in folders])
    return pack, folders, sub

def lzma_filter(cid, props):
    if cid == b'\x03\x01\x01':
        d = props[0]; lc = d % 9; d //= 9; lp = d % 5; pb = d // 5
        return {'id': lzma.FILTER_LZMA1, 'dict_size': struct.unpack('<I', props[1:5])[0], 'lc': lc, 'lp': lp, 'pb': pb}
    if cid == b'\x21':
        p = props[0]; ds = (2 | (p & 1)) << (p // 2 + 11) if p < 40 else 0xFFFFFFFF
        return {'id': lzma.FILTER_LZMA2, 'dict_size': ds}
    if cid == b'\x03\x03\x01\x03': return {'id': lzma.FILTER_X86}
    if cid == b'\x03': return {'id': lzma.FILTER_DELTA, 'dist': props[0] + 1}
    raise ValueError('unsupported coder %s' % cid.hex())

def decode_folder(fh, offset, f, packsizes, out_size, sink):
    coders = f['coders']
    if len(coders) == 1 and coders[0]['id'] == b'\x00':
        fh.seek(offset); remaining = out_size
        while remaining:
            c = fh.read(min(1 << 22, remaining)); sink(c); remaining -= len(c)
        return
    # chain: coder 0 is outermost; follow bonds to build a linear filter list (packed stream feeds last coder)
    order = [0]; bonds = dict((ii, oi) for ii, oi in f['bonds'])
    filters = []
    idx = 0
    while True:
        filters.append(lzma_filter(coders[idx]['id'], coders[idx]['props']))
        if idx in bonds: idx = bonds[idx]
        else: break
    filters.reverse()  # lzma applies decode from last filter to first: raw chain wants [bcj, lzma]
    filters = list(reversed(filters))
    # python wants filter chain in encode order: e.g. [X86, LZMA2]
    flt = [x for x in filters if x['id'] not in (lzma.FILTER_LZMA1, lzma.FILTER_LZMA2)] + \
          [x for x in filters if x['id'] in (lzma.FILTER_LZMA1, lzma.FILTER_LZMA2)]
    dec = lzma.LZMADecompressor(format=lzma.FORMAT_RAW, filters=flt)
    fh.seek(offset); remaining = sum(packsizes); produced = 0
    while remaining and produced < out_size:
        c = fh.read(min(1 << 22, remaining)); remaining -= len(c)
        out = dec.decompress(c)
        if produced + len(out) > out_size: out = out[:out_size - produced]
        produced += len(out); sink(out)
    while produced < out_size and not dec.eof:
        out = dec.decompress(b'', max_length=1 << 22)
        if not out: break
        if produced + len(out) > out_size: out = out[:out_size - produced]
        produced += len(out); sink(out)
    if produced != out_size: raise IOError('short output %d/%d' % (produced, out_size))

def decode_to_bytes(fh, base, pack, folders):
    pos = base + pack[0]; buf = []
    for f in folders:
        n = 1 if f['packed'] is None else len(f['packed'])
        ps = pack[1][:n]; pack = (pack[0], pack[1][n:])
        decode_folder(fh, pos, f, ps, unpack_size(f), buf.append); pos += sum(ps)
    return b''.join(buf)

def main(path, outdir):
    fh = open(path, 'rb'); sig = fh.read(32)
    assert sig[:6] == b"7z\xbc\xaf'\x1c"
    off, size, _ = struct.unpack('<QQI', sig[12:32])
    fh.seek(32 + off); hdr = fh.read(size); base = 32
    while hdr[0] == 0x17:
        r = R(hdr); r.byte(); pack, folders, _ = read_streams_info(r)
        hdr = decode_to_bytes(fh, base, pack, folders)
    r = R(hdr); assert r.byte() == 1
    t = r.byte(); pack = folders = sub = None; names = []; empty = []
    if t == 2:
        while r.byte() != 0: r.bytes(r.num())
        t = r.byte()
    if t == 4:
        pack, folders, sub = read_streams_info(r); t = r.byte()
    if t == 5:
        nfiles = r.num(); empty = [False]*nfiles
        while True:
            pt = r.byte()
            if pt == 0: break
            sz = r.num(); data = r.bytes(sz)
            if pt == 14: empty = R(data).bits(nfiles)
            elif pt == 17:
                names = data[1:].decode('utf-16-le').split('\x00')[:nfiles]
    os.makedirs(outdir, exist_ok=True)
    streams = iter(sub[1]); fi = 0
    pos = base + pack[0]; packsizes = list(pack[1])
    for fo, f in enumerate(folders):
        n = 1 if f['packed'] is None else len(f['packed'])
        ps = packsizes[:n]; packsizes = packsizes[n:]
        count = sub[0][fo]
        sizes = [next(streams) for _ in range(count)]
        targets = []
        for s in sizes:
            while empty[fi]: fi += 1
            targets.append((names[fi], s)); fi += 1
        state = {'i': 0, 'left': targets[0][1] if targets else 0, 'fh': None}
        def opennext():
            name, s = targets[state['i']]
            dest = os.path.join(outdir, os.path.normpath(name).lstrip('/'))
            assert os.path.abspath(dest).startswith(os.path.abspath(outdir))
            os.makedirs(os.path.dirname(dest) or outdir, exist_ok=True)
            print('extract', name, s, flush=True)
            state['fh'] = open(dest, 'wb'); state['left'] = s
        if targets: opennext()
        def sink(chunk):
            while chunk:
                k = min(len(chunk), state['left'])
                state['fh'].write(chunk[:k]); chunk = chunk[k:]; state['left'] -= k
                if state['left'] == 0:
                    state['fh'].close(); state['i'] += 1
                    if state['i'] < len(targets): opennext()
        decode_folder(fh, pos, f, ps, unpack_size(f), sink)
        pos += sum(ps)

if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
