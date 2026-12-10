"""Read files from a PS1 MODE2/2352 BIN image (ISO9660).
python3 -I psxiso.py BIN ls            -> list all files with LBA/size
python3 -I psxiso.py BIN get PATH OUT  -> extract file (form1 user data)
python3 -I psxiso.py BIN raw PATH OUT  -> extract raw 2352-byte sectors (for STR/XA)
"""
import struct, sys

SECTOR = 2352

class Disc:
    def __init__(s, path): s.f = open(path, 'rb')
    def raw(s, lba): s.f.seek(lba * SECTOR); return s.f.read(SECTOR)
    def user(s, lba):
        r = s.raw(lba)
        form2 = r[18] & 0x20
        return r[24:24 + (2324 if form2 else 2048)]
    def data(s, lba, size):
        out = bytearray(); n = (size + 2047) // 2048
        for i in range(n): out += s.raw(lba + i)[24:24 + 2048]
        return bytes(out[:size])
    def walk(s):
        pvd = s.user(16); assert pvd[1:6] == b'CD001'
        root = pvd[156:156 + 34]
        res = []
        def rec(lba, size, prefix):
            buf = s.data(lba, size); p = 0
            while p < len(buf):
                ln = buf[p]
                if ln == 0: p = (p // 2048 + 1) * 2048; continue
                e = buf[p:p + ln]; p += ln
                elba = struct.unpack('<I', e[2:6])[0]; esz = struct.unpack('<I', e[10:14])[0]
                flags = e[25]; nl = e[32]; name = e[33:33 + nl]
                if name in (b'\x00', b'\x01'): continue
                name = name.decode('ascii', 'replace').split(';')[0]
                if flags & 2: rec(elba, esz, prefix + name + '/')
                else: res.append((prefix + name, elba, esz))
        rec(struct.unpack('<I', root[2:6])[0], struct.unpack('<I', root[10:14])[0], '/')
        return res

if __name__ == '__main__':
    d = Disc(sys.argv[1]); cmd = sys.argv[2]
    files = d.walk()
    if cmd == 'ls':
        for n, l, sz in files: print('%-40s lba=%7d size=%10d' % (n, l, sz))
    else:
        want = sys.argv[3].upper(); out = sys.argv[4]
        for n, l, sz in files:
            if n.upper() == want:
                with open(out, 'wb') as o:
                    if cmd == 'get': o.write(d.data(l, sz))
                    else:
                        for i in range((sz + 2047) // 2048): o.write(d.raw(l + i))
                break
        else: sys.exit('not found')
