"""Extract Stage 10's native MCQ from a US retail BIN. No palette conversion."""
import argparse
import struct
from pathlib import Path
from psxiso import Disc
from lod import mrg_entries


def read_stage(path):
    disc = Disc(path)
    try:
        _, start, size = next(entry for entry in disc.walk() if entry[0].endswith('/DRGN0.BIN'))
        # Top-level MRG offsets are sectors relative to the container.
        offset = 8 + (2497 + 10) * 8
        table = disc.data(start, offset + 8)
        sector, length = struct.unpack_from('<II', table, offset)
        if table[:4] != b'MRG\x1a' or sector*2048 + length > size:
            raise ValueError('Invalid Stage 10 archive entry')
        return mrg_entries(disc.data(start + sector, length), 1)
    finally:
        disc.f.close()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc')
    parser.add_argument('output')
    args = parser.parse_args()
    image = read_stage(args.disc)[1]
    if image[:4] != b'MCQ\x02':
        raise ValueError('Expected the prairie MCQ')
    Path(args.output).write_bytes(image)
