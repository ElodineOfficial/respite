"""Render the game's menu sound effects (cursor, confirm, back, can't) from the player's disc 4 into MenuSfx.bin.

Usage:  python export_menu_sounds.py OUT_MenuSfx.bin DRGN0.BIN

Where they come from (all read from the disc; worked out from SCUS_945.86 and TTLE.OV_):
  The title overlay (TTLE) plays sounds through the game's menu-sound call (SCUS 0x80019a60, sound type 0) with
  sound 1 when the cursor moves, 2 on confirm and 3 on back; the field menus (S_ITEM) add 40 for "can't do that".
  It loads no music of its own. Type 0's bank is DRGN0 file 5739 (loaded by SCUS 0x8001e5ec), an MRG of four parts:
    1  u16 per sound: high byte = the sound's sequence number
    2  'SShd' sound header, its offsets at 0x10:
         +0x14  velocity map (identity here)
         +0x1c  sequence table: u16 ?, u16 ?, u16 count-1, then u16 offsets from the table's start
         +0x20  program block: 16-byte header, 16-byte channel records (byte 14 = channel volume), then at +400
                u16 count-1 and u16 offsets (from +400) to programs: 8-byte header (byte 1 volume, 6 first key,
                7 last key) and one 16-byte layer per key (a sound-effect "drum kit": each key is its own sound)
    3  sample body (SPU ADPCM), uploaded to sound RAM at 0x1010 (byte address)
  A layer (SCUS 0x80046224 sets the voice from it): byte 2 root key, 3 fine tune (1/16 semitone, signed),
  4-5 sample start (x8 bytes into the body), 6-7 ADSR1, 8-9 ADSR2, 11 volume, 12 pan, 15 bit 7 reverb.
  Sequences are MIDI-like: status a0 = key on (key, velocity, program; velocity 0 = key off), b0 = controller,
  ff 2f 00 = end; each event is followed by a MIDI variable-length delta at 480 ticks a second (the driver's sound-
  effect tempo, SCUS 0x8004a664: 60 x 480 / 60).
  Pitch (SCUS 0x80048998): 4096 x 2^((key - root)/12 + fine/192) (4096 = 44.1 kHz).
  Volume (SCUS 0x80048ab8): channel volume x program volume x velocity x layer volume >> 14, x pan table >> 7,
  out of 0x3fff (pan table SCUS 0x80059f3c: 120/128 each side at centre).
The SPU is modelled here: ADPCM decoding, the ADSR envelope generator, 44.1 kHz output with cubic interpolation in
place of the chip's 4-point Gaussian table. Reverb is left out (one layer of the confirm sound has it on).

MenuSfx.bin: 'LODS' u32 version=1, u8 count, count * (u8 sound, u32 wavLength, a 16-bit stereo 44.1 kHz WAV).
"""
import sys, os, struct, io, wave
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import lod
from lod import mrg_entries

MENU_BANK = 5739
SOUNDS = [1, 2, 3, 40]          # cursor, confirm, back, can't
RATE = 44100
TICKS_PER_SECOND = 480.0
PAN = None                      # filled from the table below (SCUS 0x80059f3c, pairs L, R by pan / 4)
PAN_TABLE = [128, 0, 128, 8, 128, 16, 128, 24, 128, 32, 128, 40, 128, 48, 128, 56, 128, 64, 128, 72, 128, 80, 128,
             88, 128, 96, 128, 104, 128, 112, 120, 120, 120, 120, 112, 128, 104, 128, 96, 128, 88, 128, 80, 128, 72,
             128, 64, 128, 56, 128, 48, 128, 40, 128, 32, 128, 24, 128, 16, 128, 8, 128, 0, 128]
FILTERS = [(0, 0), (60, 0), (115, -52), (98, -55), (122, -60)]

def decode_adpcm(body, start):
    """SPU ADPCM from a byte offset to the block with the end flag. Returns samples and the loop start (or None)."""
    out = []; old = older = 0; p = start; loop = None
    while p + 16 <= len(body):
        sh, fl = body[p] & 15, min(body[p] >> 4, 4); flags = body[p + 1]
        if flags & 4: loop = len(out)
        f0, f1 = FILTERS[fl]
        for i in range(28):
            b = body[p + 2 + i // 2]; nib = (b >> (4 * (i & 1))) & 15
            s = (nib << 12) & 0xffff
            if s & 0x8000: s -= 0x10000
            s = (s >> sh) + (old * f0 + older * f1 + 32) // 64
            s = max(-32768, min(32767, s)); older, old = old, s; out.append(s)
        p += 16
        if flags & 1: return np.array(out, np.float64), (loop if flags & 2 else None)
    return np.array(out, np.float64), None

class Envelope:
    """The SPU's ADSR generator, one step per output sample."""
    def __init__(s, adsr1, adsr2):
        s.a1, s.a2 = adsr1, adsr2; s.level = 0; s.phase = 'attack'; s.counter = 0
        s.sustain = ((adsr1 & 15) + 1) * 0x800
    def rate(s, exp, decrease, shift, step):
        cycles = 1 << max(0, shift - 11); step = step << max(0, 11 - shift)
        if exp and not decrease and s.level > 0x6000: cycles *= 4
        if exp and decrease: step = (step * s.level) >> 15
        return cycles, step
    def key_off(s): s.phase = 'release'; s.counter = 0
    def tick(s):
        a1, a2 = s.a1, s.a2
        if s.phase == 'attack': exp, dec, shift, step = a1 >> 15, 0, (a1 >> 10) & 31, 7 - ((a1 >> 8) & 3)
        elif s.phase == 'decay': exp, dec, shift, step = 1, 1, (a1 >> 4) & 15, -8
        elif s.phase == 'sustain':
            dec = (a2 >> 14) & 1; exp, shift, st = a2 >> 15, (a2 >> 8) & 31, (a2 >> 6) & 3
            step = -8 + st if dec else 7 - st
        else: exp, dec, shift, step = (a2 >> 5) & 1, 1, a2 & 31, -8
        if s.counter <= 0:
            cycles, d = s.rate(exp, dec, shift, step)
            s.level = max(0, min(0x7fff, s.level + d)); s.counter = cycles
        s.counter -= 1
        if s.phase == 'attack' and s.level >= 0x7fff: s.phase = 'decay'
        elif s.phase == 'decay' and s.level <= s.sustain: s.phase = 'sustain'
        return s.level

class Voice:
    def __init__(s, samples, loop, pitch, env, vol_l, vol_r):
        s.x, s.loop, s.pitch, s.env, s.vl, s.vr = samples, loop, pitch, env, vol_l, vol_r
        s.pos = 0.0; s.done = False
    def render(s, n):
        out = np.zeros((n, 2)); step = min(s.pitch, 0x3fff) / 4096.0; x = s.x
        for i in range(n):
            if s.done: break
            k = int(s.pos); t = s.pos - k
            if k >= len(x):
                if s.loop is None: s.done = True; break
                s.pos -= len(x) - s.loop; k = int(s.pos); t = s.pos - k
            p0 = x[k - 1] if k >= 1 else 0.0; p1 = x[k]; p2 = x[k + 1] if k + 1 < len(x) else 0.0
            p3 = x[k + 2] if k + 2 < len(x) else 0.0
            v = p1 + 0.5 * t * (p2 - p0 + t * (2 * p0 - 5 * p1 + 4 * p2 - p3 + t * (3 * (p1 - p2) + p3 - p0)))
            e = s.env.tick()
            if s.env.phase == 'release' and e <= 0: s.done = True
            v = v * e / 32768.0
            out[i, 0] = v * s.vl / 0x4000; out[i, 1] = v * s.vr / 0x4000
            s.pos += step
        return out

def pitch_of(key, root, fine):
    return int(round(4096 * 2 ** ((key - root) / 12.0 + fine / 192.0)))

class Bank:
    def __init__(s, drgn0):
        ents = mrg_entries(open(drgn0, 'rb').read())
        parts = mrg_entries(ents[MENU_BANK], 1)
        s.table, s.hd, s.body = parts[1], parts[2], parts[3]
        assert s.hd[12:16] == b'SShd', 'DRGN0 5739 is not the menu sound bank'
        offs = struct.unpack_from('<8i', s.hd, 0x10)
        s.velmap, s.seqs, s.progs = offs[1], offs[3], offs[4]
        n = struct.unpack_from('<H', s.hd, s.seqs + 4)[0] + 1
        s.seq_at = [s.seqs + struct.unpack_from('<H', s.hd, s.seqs + 6 + 2 * i)[0] for i in range(n)]
        np_ = struct.unpack_from('<H', s.hd, s.progs + 400)[0] + 1
        s.prog_at = [s.progs + 400 + struct.unpack_from('<H', s.hd, s.progs + 402 + 2 * i)[0] for i in range(np_)]
    def sequence(s, sound):
        return s.table[2 * sound + 1]             # the sound table's high byte
    def layer(s, prog, key):
        p = s.prog_at[prog]; first, last = s.hd[p + 6], s.hd[p + 7]
        if not first <= key <= last: return None
        return s.hd[p:p + 8], s.hd[p + 8 + 16 * (key - first): p + 24 + 16 * (key - first)]
    def render(s, sound, channel=0):
        seq = s.sequence(sound); p = s.seq_at[seq]; hd = s.hd
        chan_vol = hd[s.progs + 16 + 16 * channel + 14]
        events = []; t = 0.0; status = 0
        while True:
            b = hd[p]
            if b & 0x80: status = b; p += 1
            if status == 0xff:
                if hd[p] == 0x2f: break
                p += 2 + hd[p + 1]; continue
            if status & 0xf0 == 0xa0:
                key, vel, prog = hd[p], hd[p + 1], hd[p + 2]; p += 3
                events.append((t, key, vel, prog))
            else:
                raise ValueError('sound %d: event %02x not handled' % (sound, status))
            d = 0
            while True:
                c = hd[p]; p += 1; d = (d << 7) | (c & 0x7f)
                if not c & 0x80: break
            t += d / TICKS_PER_SECOND
        voices = []; total = int(RATE * 3); mix = np.zeros((total, 2)); cursor = 0; pending = list(events)
        while cursor < total:
            while pending and int(pending[0][0] * RATE) <= cursor:
                t0, key, vel, prog = pending.pop(0)
                if vel == 0:
                    for v in voices:
                        if getattr(v, 'key', None) == key: v.env.key_off()
                    continue
                ph, ly = s.layer(prog, key)
                root, fine = ly[2], struct.unpack_from('<b', ly, 3)[0]
                addr, adsr1, adsr2 = struct.unpack_from('<HHH', ly, 4)
                x, loop = decode_adpcm(s.body, addr * 8)
                velm = hd[s.velmap + 2 + vel]
                v = ((chan_vol * ph[1] * velm * ly[11]) >> 14)
                pan = ly[12]; i = (pan >> 1) & 0x7ffe
                voice = Voice(x, loop, pitch_of(key, root, fine), Envelope(adsr1, adsr2),
                              (v * PAN_TABLE[i]) >> 7, (v * PAN_TABLE[i + 1]) >> 7)
                voice.key = key; voices.append(voice)
            nxt = int(pending[0][0] * RATE) if pending else total
            n = min(nxt, total) - cursor
            if n <= 0: n = 1
            for v in voices:
                if not v.done: mix[cursor:cursor + n] += v.render(n)
            cursor += n
            if not pending and all(v.done for v in voices): break
        mix = mix[:cursor]
        nz = np.nonzero(np.abs(mix).max(1) > 0.5)[0]
        if len(nz): mix = mix[:nz[-1] + 1]
        return np.clip(np.round(mix), -32768, 32767).astype('<i2')

def wav_bytes(pcm):
    f = io.BytesIO(); w = wave.open(f, 'wb'); w.setnchannels(2); w.setsampwidth(2); w.setframerate(RATE)
    w.writeframes(pcm.tobytes()); w.close(); return f.getvalue()

def main():
    out, drgn0 = sys.argv[1:3]
    bank = Bank(drgn0)
    blobs = []
    for snd in SOUNDS:
        pcm = bank.render(snd); w = wav_bytes(pcm); blobs.append((snd, w))
        print('sound %d: sequence %d, %.3f s, peak %.3f' % (snd, bank.sequence(snd), len(pcm) / RATE, np.abs(pcm).max() / 32768.0))
    with open(out, 'wb') as f:
        f.write(b'LODS' + struct.pack('<IB', 1, len(blobs)))
        for snd, w in blobs: f.write(struct.pack('<BI', snd, len(w)) + w)
    if len(sys.argv) > 3:   # optional: also write the WAVs to a folder, to listen to
        os.makedirs(sys.argv[3], exist_ok=True)
        for snd, w in blobs: open(os.path.join(sys.argv[3], 'menu-sound-%d.wav' % snd), 'wb').write(w)

if __name__ == '__main__':
    main()
