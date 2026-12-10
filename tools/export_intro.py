"""The boot movie, from your own disc 1: /STR/DEMOH.IKI, the montage the game plays before its title screen (the
captioned trailer with the logo reveal). /STR/OPENH.IKI is the cutscene that starts a new game; pass --movie PATH to
export a different one.

Writes app/Intro.bin (the video) and app/Intro.xa (its soundtrack).
  Intro.bin 'LODM' v1: u16 width, u16 height, u32 frames, then per frame (u32 start in ms, u32 size, JPEG bytes).
  A frame's start is its first sector / 150 (the PlayStation reads 150 sectors a second at double speed; these
  movies put a frame every 10 sectors: 15 fps). Intro.xa 'LODX' v1: u32 rate, u8 stereo, 3 pad bytes, u32 sectors,
  then each audio sector's 2,304 bytes of CD-XA ADPCM (18 sound groups of 128), unchanged from the disc: a quarter
  the size of the PCM. app/Intro.cs decodes it to a WAV in memory (the same steps as iki.xa_audio).
Decoding is tools/iki.py (the .iki frame variant of PlayStation STR video).
Usage: python export_intro.py APP_DIR "Legend of Dragoon, The (USA) (Disc 1).bin"
"""
import io, os, struct, sys, wave
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from PIL import Image
import iki
from psxiso import Disc

MOVIE = '/STR/DEMOH.IKI'

def raw_file(disc_path, name):
    d = Disc(disc_path)
    for path, lba, size in d.walk():
        if path == name:
            n = (size + 2047) // 2048
            return b''.join(d.raw(lba + i) for i in range(n))
    raise SystemExit(name + ' not found on ' + disc_path)

def main():
    out_dir, disc = sys.argv[1], sys.argv[2]
    movie = sys.argv[sys.argv.index('--movie') + 1] if '--movie' in sys.argv else MOVIE
    raw = raw_file(disc, movie)
    frames = []
    w = h = 0
    for fno, start, data in iki.frames(raw):
        img = iki.decode_frame(data); h, w = img.shape[:2]
        buf = io.BytesIO(); Image.fromarray(img).save(buf, 'JPEG', quality=88, optimize=True)
        frames.append((start * 1000 // 150, buf.getvalue()))
    with open(os.path.join(out_dir, 'Intro.bin'), 'wb') as f:
        f.write(b'LODM' + struct.pack('<IHHI', 1, w, h, len(frames)))
        for ms, jpg in frames: f.write(struct.pack('<II', ms, len(jpg))); f.write(jpg)
    rate, stereo, pcm = iki.xa_audio(raw)
    sectors = []
    for i in range(len(raw) // iki.SECTOR):
        sec = raw[i * iki.SECTOR:(i + 1) * iki.SECTOR]
        if sec[18] & 4: sectors.append(sec[24:24 + 2304])
    with open(os.path.join(out_dir, 'Intro.xa'), 'wb') as f:
        f.write(b'LODX' + struct.pack('<IIB3xI', 1, rate, stereo, len(sectors))); f.write(b''.join(sectors))
    if '--wav' in sys.argv:                                  # a reference decode, for checking the player's
        with wave.open(os.path.join(out_dir, 'Intro-reference.wav'), 'wb') as wv:
            wv.setnchannels(2 if stereo else 1); wv.setsampwidth(2); wv.setframerate(rate); wv.writeframes(pcm.astype('<i2').tobytes())
    print('Intro: %d frames %dx%d, %.1f s; audio %d Hz %s, %.1f s' % (len(frames), w, h, frames[-1][0] / 1000.0, rate,
          'stereo' if stereo else 'mono', len(pcm) / float(rate)))

if __name__ == '__main__':
    main()
