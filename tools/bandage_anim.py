"""The opening of The Shack: Rose sits on the chopping stump in the shack while Zieg kneels and bandages her shin.

A callback to the hut scene on disc 1 (DRGN21, map 42): Lavitz's "Tut, such a trifle wound.", Shana kneeling to
tend it ("I learned first aid…"), Dart sitting down to talk. The animations are the game's own from that scene's
object bundle (DRGN21 entry 128):
  Shana  (object 2) slot 9  - rising from a kneel (played backwards it is kneeling down)
                    slot 10 - kneeling, hands working: the first aid
  Dart   (object 0) slot 23 - sitting down
                    slot 24 - seated, talking with his hands
They are retargeted here onto Zieg (Dart's skeleton, DRGN24 758 object 2) and Rose (DRGN24 758 object 1).

How: field animations place every part on its own (rotation Rz.Ry.Rx in 1/4096 turns and a translation that is
the part's joint, both relative to the model origin). Every one of these models uses the same body plan; Rose has
the same 15 parts in another order, plus two hanging hair pieces. So for each frame, each part takes the source
part's turn away from the source's rest pose (slot 1, key 0) and applies it to the target's own rest orientation;
joints are rebuilt down the target's own bone chain (hips -> chest -> head / arms; hips -> legs), so limb lengths
stay the target's. The hips' own movement is scaled by hip height, and each frame is set on the floor where the
source touches it.

Cast roles (Cast.bin):
  Zieg: 5 tending loop (Shana 10), 6 rising (Shana 9)
  Rose: 5 seated, breathing (Dart 24's first key), 6 rising (Dart 23 backwards), 7 seated talk (Dart 24)
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from lod import mrg_entries
from tmd import parse_tmd, read_anim
import export_cast as ec

LOOP, RISE, SEATED_TALK = 5, 6, 7
FPS = 20.0
# the shared body plan (Shana / Lavitz / Dart / Zieg part numbers): joint parents, walked root first
PARENT = {2: 8, 7: 2, 11: 2, 12: 2, 0: 11, 1: 12, 5: 0, 6: 1, 13: 8, 14: 8, 9: 13, 10: 14, 3: 9, 4: 10}
ORDER = [8, 2, 7, 11, 12, 0, 1, 5, 6, 13, 14, 9, 10, 3, 4]
THIGH = 13
SAME = {i: i for i in range(15)}
ROSE = {0: 0, 1: 1, 2: 2, 3: 3, 4: 4, 5: 7, 6: 8, 7: 9, 8: 10, 9: 11, 10: 12, 11: 13, 12: 14, 13: 15, 14: 16}
ROSE_HAIR = {5: 9, 6: 5}    # Rose's hair pieces (her part numbers) and the part each hangs from
HUT = 128                   # DRGN21: the hut's object bundle
SHANA, DART = 2, 0

def mats(keys):
    """(F, parts, 6) -> rotations (F, parts, 3, 3), joints (F, parts, 3)."""
    F, P = keys.shape[:2]
    R = np.array([[ec.rot(*(keys[f, p, :3] * 2 * np.pi / 4096)) for p in range(P)] for f in range(F)])
    return R, keys[:, :, 3:].astype(float)

def rigidity(keys):
    """Worst joint drift along the chain in a source clip (how well the body plan holds)."""
    R, T = mats(keys); worst = 0.0
    for c, p in PARENT.items():
        off0 = R[0, p].T @ (T[0, c] - T[0, p])
        for f in range(len(keys)):
            worst = max(worst, np.linalg.norm(R[f, p] @ off0 - (T[f, c] - T[f, p])))
    return worst

def retarget(src_keys, src_rest, tgt_rest, part_map, tgt_objs, extra=None, chain=True):
    """Source clip -> target (R, T) per frame, ground-matched. src_rest/tgt_rest: rest keys (parts, 6)."""
    Rs, Ts = mats(src_keys); Rs0, Ts0 = mats(src_rest[None]); Rt0, Tt0 = mats(tgt_rest[None])
    Rs0, Ts0, Rt0, Tt0 = Rs0[0], Ts0[0], Rt0[0], Tt0[0]
    k = Tt0[part_map[THIGH]][1] / Ts0[THIGH][1]
    F = len(src_keys); NP = len(tgt_rest)
    R = np.zeros((F, NP, 3, 3)); T = np.zeros((F, NP, 3))
    for f in range(F):
        Dp = {}
        for p in ORDER:
            t = part_map[p]; D = Rs[f, p] @ Rs0[p].T; Dp[p] = D
            R[f, t] = D @ Rt0[t]
            if p == 8 or not chain: T[f, t] = Tt0[t] + (Ts[f, p] - Ts0[p]) * k
            else:
                q = PARENT[p]; tq = part_map[q]
                T[f, t] = T[f, tq] + Dp[q] @ (Tt0[t] - Tt0[tq])
        inv = {v: kk for kk, v in part_map.items()}
        for t, tq in (extra or {}).items():      # parts outside the plan follow their parent rigidly
            D = R[f, tq] @ Rt0[tq].T
            R[f, t] = D @ Rt0[t]; T[f, t] = T[f, tq] + D @ (Tt0[t] - Tt0[tq])
        # floor: the target's lowest point where the source's is
        s_low = max((Rs[f, p] @ o['verts'].T).T[:, 1].max() + Ts[f, p][1] for p, o in enumerate(SRC_OBJS))
        t_low = max((R[f, i] @ o['verts'].T).T[:, 1].max() + T[f, i][1] for i, o in enumerate(tgt_objs))
        T[f, :, 1] += s_low - t_low
    return R, T

def verts(objs, R, T):
    return np.array([np.concatenate([o['verts'] @ R[f, i].T + T[f, i] for i, o in enumerate(objs)])
                     for f in range(len(R))], np.float32)

def frames_of(keys, loop):
    """The game's keys -> 20 fps keys (two per key, Catmull-Rom), as the cast exporter does."""
    k = ec.catmull(keys, 2)
    if not loop: k = k[:-1]                     # a one-shot clip must not blend back into its first key
    return k

def breathe(R, T, chest, upper, seconds=4.2, deg=0.8):
    """A held seated pose made to breathe: the upper body rocks gently about the chest joint."""
    n = int(round(seconds * FPS)); outR = np.repeat(R[:1], n, 0); outT = np.repeat(T[:1], n, 0)
    for f in range(n):
        a = np.radians(deg) * np.sin(2 * np.pi * f / n); c, s = np.cos(a), np.sin(a)
        L = np.array([[1, 0, 0], [0, c, -s], [0, s, c]]); P = T[0, chest]
        for i in upper:
            outR[f, i] = L @ R[0, i]; outT[f, i] = P + L @ (T[0, i] - P)
    return outR, outT

def bend(R, T, pivot, parts, angles):
    """Turn the given parts about the pivot joint's side-to-side axis (model x), per frame: positive bends forward
    (the model faces -z, y is down)."""
    R = R.copy(); T = T.copy()
    for f, a in enumerate(angles):
        if not a: continue
        c, s_ = np.cos(a), np.sin(a); L = np.array([[1, 0, 0], [0, c, -s_], [0, s_, c]]); P = T[f, pivot].copy()
        for i in parts:
            R[f, i] = L @ R[f, i]; T[f, i] = P + L @ (T[f, i] - P)
    return R, T

# Shana's first aid was for Lavitz standing. Bending Zieg over Rose's shin would bring his head to hers (a seated
# person's head is only ~20 units behind her shins), so he kneels upright as Shana did and Rose leans back a little.
ZIEG_BEND = 0.0; ROSE_LEAN = np.radians(-9.0)
SEAT_LIFT = 0.0     # (4.2.1 raised her 4; with her legs taken by direction she sits at the stool's own height, 23.9 vs 23.5)
ZIEG_UPPER = [2, 7, 11, 12, 0, 1, 5, 6]

# Rose's legs. Her standing pose shifts her weight onto one leg (right foot back, on its toes), so carrying Dart's
# leg *movement* over left her seated legs lopsided and crossed. Instead her legs take the *directions* of his: each
# thigh and shin points where his does with its knee facing his knee's way; each foot points its toes and its top
# where his do. Joints are rebuilt from her hips along her own leg lengths. The two models are built differently
# (his leg parts hang along their local y at rest, hers lie along their local x), so directions, not rotations,
# are what carry over.
LEGS = [  # (Dart part, Rose part, Rose parent part, kind)
    (13, 15, 10, 'bone'), (9, 11, 15, 'bone'), (3, 3, 11, 'foot'),
    (14, 16, 10, 'bone'), (10, 12, 16, 'bone'), (4, 4, 12, 'foot')]
DART_CHILD = {13: 9, 9: 3, 14: 10, 10: 4}

def _frame(a, b):
    a = a / np.linalg.norm(a); b = b - a * np.dot(a, b); b = b / np.linalg.norm(b)
    return np.stack([a, b, np.cross(a, b)], 1)

def legs_by_direction(src_keys, src_rest, R, T, rose_rest):
    Rs, Ts = mats(src_keys); Rs0, Ts0 = mats(src_rest[None]); Rr0, Tr0 = mats(rose_rest[None])
    Rs0, Ts0, Rr0, Tr0 = Rs0[0], Ts0[0], Rr0[0], Tr0[0]
    fwd, up = np.array([0, 0, -1.0]), np.array([0, -1.0, 0])
    R = R.copy(); T = T.copy()
    for f in range(len(R)):
        for d, r, par, kind in LEGS:
            if kind == 'bone':
                bd = Rs0[d].T @ (Ts0[DART_CHILD[d]] - Ts0[d]); sd = Rs0[d].T @ fwd       # his bone and knee, own frame
                br = np.array([1.0, 0, 0]); sr = Rr0[r].T @ fwd                           # hers
            else:
                bd = Rs0[d].T @ fwd; sd = Rs0[d].T @ up                                   # toes, top of the foot
                br = np.array([1.0, 0, 0]); sr = Rr0[r].T @ up
            want = _frame(Rs[f, d] @ bd, Rs[f, d] @ sd)          # where his part points this frame (world)
            R[f, r] = want @ _frame(br, sr).T                    # hers, turned to point the same way
            # joint: her own offset from her parent's joint, carried by the parent's new orientation
            T[f, r] = T[f, par] + R[f, par] @ (Rr0[par].T @ (Tr0[r] - Tr0[par]))
    return R, T

def ground(objs, R, T, lift=0.0):
    """Each frame: the lowest point on the floor (y = 0), then raised by lift."""
    T = T.copy()
    for f in range(len(R)):
        low = max((R[f, i] @ o['verts'].T).T[:, 1].max() + T[f, i][1] for i, o in enumerate(objs))
        T[f, :, 1] -= low + lift
    return T

# Dart sits with his feet well out in front of him. With Zieg kneeling at her shins that put her boots into his
# knees (plain to see at 768 x 512), so her shins swing back under the stool about the knee, by ROSE_TUCK, and each
# foot then pitches (toes down) by whatever angle sets the boot back on the floor.
ROSE_TUCK = np.radians(14.0)
ROSE_SHINS = ((11, 3), (12, 4))   # (shin, foot), her part numbers

def _pitch(a):
    c, s_ = np.cos(a), np.sin(a); return np.array([[1, 0, 0], [0, c, -s_], [0, s_, c]])

def _low(objs, R, T, f, i):
    return ((R[f, i] @ objs[i]['verts'].T).T[:, 1] + T[f, i][1]).max()

def tuck(objs, R, T, weights):
    """Swing the shins back by ROSE_TUCK x weight; each foot pitches so its lowest point rests where it was."""
    R = R.copy(); T = T.copy()
    floor = {foot: _low(objs, R, T, 0, foot) for shin, foot in ROSE_SHINS}
    toe = {}
    for shin, foot in ROSE_SHINS:   # the foot's own counter-turn, solved once on the first frame
        R1, T1 = R[:1].copy(), T[:1].copy(); L = _pitch(ROSE_TUCK); P = T1[0, shin].copy()
        for i in (shin, foot): R1[0, i] = L @ R1[0, i]; T1[0, i] = P + L @ (T1[0, i] - P)
        lo, hi = -ROSE_TUCK, 2 * ROSE_TUCK     # from level again to pointing further down
        for _ in range(40):
            mid = (lo + hi) / 2; Rf = R1.copy(); Rf[0, foot] = _pitch(mid) @ R1[0, foot]
            if _low(objs, Rf, T1, 0, foot) < floor[foot]: lo = mid   # still off the floor: turn back less
            else: hi = mid
        toe[foot] = hi / ROSE_TUCK   # as a fraction of the tuck, so partial weights scale with it
    for f, w in enumerate(weights):
        if not w: continue
        for shin, foot in ROSE_SHINS:
            L = _pitch(ROSE_TUCK * w); P = T[f, shin].copy()
            for i in (shin, foot): R[f, i] = L @ R[f, i]; T[f, i] = P + L @ (T[f, i] - P)
            R[f, foot] = _pitch(ROSE_TUCK * w * toe[foot]) @ R[f, foot]
    return R, T

SRC_OBJS = None
MEASURE = {}
def build(d1, zieg_objs, zieg_rest, rose_objs, rose_rest):
    """Returns {'Zieg': [(role, verts, fps)], 'Rose': [...]}."""
    global SRC_OBJS
    top = mrg_entries(open(d1, 'rb').read()); se = mrg_entries(top[HUT], 1)
    def src(k, slot): return read_anim(se[k * 33 + slot])[0]
    out = {'Zieg': [], 'Rose': []}
    # Zieg <- Shana
    SRC_OBJS = parse_tmd(se[SHANA * 33][12:]); rest = src(SHANA, 1)[0]
    for name, keys in (('Shana 9', src(SHANA, 9)), ('Shana 10', src(SHANA, 10))):
        r = rigidity(keys); print(name, 'joint drift along the chain %.1f' % r); assert r < 5, name
    R, T = retarget(frames_of(src(SHANA, 10), True), rest, zieg_rest, SAME, zieg_objs)
    R, T = bend(R, T, 8, ZIEG_UPPER, [ZIEG_BEND] * len(R))
    out['Zieg'].append((LOOP, verts(zieg_objs, R, T), FPS)); MEASURE['Zieg loop'] = (R, T)
    R, T = retarget(frames_of(src(SHANA, 9), False), rest, zieg_rest, SAME, zieg_objs)
    n = len(R); w = [max(0.0, 1 - f / (0.45 * n)) for f in range(n)]          # straighten as he rises
    R, T = bend(R, T, 8, ZIEG_UPPER, [ZIEG_BEND * x * x * (3 - 2 * x) for x in w])
    out['Zieg'].append((RISE, verts(zieg_objs, R, T), FPS))
    # Rose <- Dart
    SRC_OBJS = parse_tmd(se[DART * 33][12:]); rest = src(DART, 1)[0]
    # Dart's clips don't hold his joints rigid along a chain (his thighs and upper arms drift up to 10 units from
    # every candidate parent), so Rose, who is his height, takes each joint's own movement directly instead.
    talk = frames_of(src(DART, 24), False)
    R, T = retarget(talk, rest, rose_rest, ROSE, rose_objs, ROSE_HAIR, chain=False)
    R, T = legs_by_direction(talk, rest, R, T, rose_rest); T = ground(rose_objs, R, T)
    R, T = tuck(rose_objs, R, T, [1.0] * len(R))
    upper = [ROSE[i] for i in (2, 7, 11, 12, 0, 1, 5, 6)] + list(ROSE_HAIR)
    R, T = bend(R, T, ROSE[8], upper, [ROSE_LEAN] * len(R))
    T = T.copy(); T[:, :, 1] -= SEAT_LIFT
    MEASURE['Rose seated'] = (R, T)
    bR, bT = breathe(R, T, ROSE[2], upper)
    out['Rose'].append((LOOP, verts(rose_objs, bR, bT), FPS))
    rise = frames_of(src(DART, 23), False)[::-1]
    R2, T2 = retarget(rise, rest, rose_rest, ROSE, rose_objs, ROSE_HAIR, chain=False)
    R2, T2 = legs_by_direction(rise, rest, R2, T2, rose_rest); T2 = ground(rose_objs, R2, T2)
    n = len(R2); R2, T2 = tuck(rose_objs, R2, T2, [1 - min(1.0, f / (0.4 * n)) ** 2 * (3 - 2 * min(1.0, f / (0.4 * n))) for f in range(n)])
    T2 = ground(rose_objs, R2, T2)   # the tuck lets go as she rises: keep her boots on the floor while it does
    n = len(R2); R2, T2 = bend(R2, T2, ROSE[8], upper, [ROSE_LEAN * max(0.0, 1 - f / (0.4 * n)) for f in range(n)])
    for f in range(n):   # the lift eases out over the first 60%, so she stands on the floor
        x_ = min(1.0, f / (0.6 * n)); T2[f, :, 1] -= SEAT_LIFT * (1 - x_ * x_ * (3 - 2 * x_))
    out['Rose'].append((RISE, verts(rose_objs, R2, T2), FPS))
    out['Rose'].append((SEATED_TALK, verts(rose_objs, R, T), FPS))
    return out
