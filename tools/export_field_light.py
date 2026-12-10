"""Usage: python export_field_light.py DRGN21.BIN DRGN24.BIN DRGN0.BIN Cast.bin FieldLight.bin"""
import struct
import sys
from pathlib import Path
import numpy as np
from castrender import load_cast
from lod import mrg_entries, bpe
from tmd import parse_tmd


def unit(v):
    length = np.linalg.norm(v)
    return v / length if length else np.zeros(3)


def lighting(tmd, model):
    # Express each authored corner normal in its triangle's local frame. The
    # runtime can rotate it with the baked pose, including the custom animations.
    corners = []
    offset = 0
    for part in parse_tmd(tmd):
        for face in part['prims']:
            if face.get('skip'):
                continue
            for tri in ([(0, 1, 2), (1, 3, 2)] if face['n'] == 4 else [(0, 1, 2)]):
                indices = [face['idx'][i] for i in tri]
                if tuple(i + offset for i in indices) != model.tris[len(corners)][:3]:
                    raise ValueError('Cast triangle mismatch: ' + model.name)
                a, b, c = part['verts'][indices].astype(float)
                tangent = unit(b - a)
                normal = unit(np.cross(tangent, c - a))
                basis = np.array([tangent, np.cross(normal, tangent), normal])
                source = face.get('nrm')
                values = [basis @ unit(part['normals'][source[i]]) for i in tri] if source and np.any(normal) else np.zeros((3, 3))
                corners.append(values)
        offset += len(part['verts'])
    if len(corners) != model.nt:
        raise ValueError('Cast length mismatch: ' + model.name)
    return np.rint(np.array(corners) * 32767).astype('<i2')


def main(d1, d4, common, cast, output):
    models = load_cast(cast)
    records = {}
    for file, entries in [(d4, [('Rose',758,1), ('Zieg',758,2), ('Lookout',593,2), ('Shirley',986,1), ('Recruit',593,4)]),
                          (d1, [('Tree',131,4)]), (common, [('Arthur',3137+254,32)])]:
        top = mrg_entries(Path(file).read_bytes())
        for name, entry, obj in entries:
            package = top[entry]
            if name == 'Arthur':
                tmd = mrg_entries(bpe(package), 1)[obj][12:]
            else:
                tmd = mrg_entries(package, 1)[obj*33][12:]
            records[name] = lighting(tmd, models[name])
    if records.keys() != models.keys():
        raise ValueError('Cast roster mismatch')
    with open(output, 'wb') as out:
        out.write(b'FLN1' + struct.pack('<H', len(records)))
        for name, values in records.items():
            out.write(bytes([len(name)]) + name.encode('ascii') + struct.pack('<H', len(values)) + values.tobytes())
            print(name, len(values), 'triangles')


if __name__ == '__main__':
    main(*sys.argv[1:])
