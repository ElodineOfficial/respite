"""Idle variations: small things people do while standing about, so nobody on the field just breathes in place.

Each variation is one breath long and is built on the model's own idle (the smoothed breathing loop that is Cast.bin
clip 0), so it starts and ends exactly on the idle's first frame: Shack.cs swaps one in for a whole breath now and
then, at the moment the idle loop comes round, and the breathing carries straight on underneath.

  clip 10  look around   head turns one way, holds, glances the other way, comes back; the chest follows a little
  clip 11  glance down   head and chest dip, as if checking a boot or thinking something over (fine mid-conversation)
  clip 12  sway          weight eases onto one foot and back: everything above the feet rolls a couple of degrees
                         about the ankles, the head rights itself a little against it (fine mid-conversation)
  clip 13  head tilt     a slow, curious tilt of the head to one side and back

Every model gets its own direction and a slightly different size of each (seeded by name), so two people doing the
same variation don't mirror each other. Parts move about their own joints with their children carried along, the
same way the game's own clips are posed (rotation and joint per part, y down, facing -z).
"""
import sys, os, zlib
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import export_cast as ec

FPS = 20.0
LOOK, GLANCE, SWAY, TILT = 10, 11, 12, 13
ROLES = (LOOK, GLANCE, SWAY, TILT)

# Per model: chest (the upper body turns about its joint), head, the parts the chest carries (head, hair, arms),
# the parts the head carries (hair), and the feet (which stay planted when the body sways).
PARTS = {
    'Rose':    dict(chest=2, head=9, upper=(2, 9, 5, 6, 13, 14, 0, 1, 7, 8), hair=(5, 6), feet=(3, 4)),
    'Zieg':    dict(chest=2, head=7, upper=(2, 7, 11, 12, 0, 1, 5, 6), hair=(), feet=(3, 4)),
    'Shirley': dict(chest=2, head=7, upper=(2, 7, 11, 12, 0, 1, 5, 6), hair=(), feet=(3, 4)),
    'Lookout': dict(chest=0, head=1, upper=(0, 1, 8, 7, 14, 2, 9, 4, 11), hair=(8,), feet=(3, 10)),
    'Recruit': dict(chest=0, head=1, upper=(0, 1, 7, 13, 2, 8, 4, 10), hair=(), feet=(3, 9)),
}

def _axis(axis, ang):
    a = np.asarray(axis, float); a = a / np.linalg.norm(a)
    K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + np.sin(ang) * K + (1 - np.cos(ang)) * K @ K

def _ease(x, a, b):
    x = min(1.0, max(0.0, (x - a) / (b - a))); return x * x * (3 - 2 * x)

def _turn(M, parts, L, P):
    out = list(M)
    for i in parts:
        R, T = out[i]; out[i] = (L @ R, P + L @ (T - P))
    return out

def _mats(fr):
    return [(ec.rot(*(np.asarray(p[:3], float) * 2 * np.pi / 4096)), np.asarray(p[3:], float)) for p in fr]

def _feel(name):
    """This model's own direction (+-1) and four size factors (0.85..1.15), fixed by its name."""
    rng = np.random.default_rng(zlib.crc32(name.encode()))
    return (1.0 if rng.random() < 0.5 else -1.0), 0.85 + 0.3 * rng.random(4)

def offsets(role, x, side, size):
    """At x (0..1 through the breath): (sway roll, chest yaw, chest pitch, head yaw, head pitch, head roll), radians."""
    d = np.radians
    if role == LOOK:
        a, b = d(30) * size[0], d(18) * size[0]
        yaw = side * (a * (_ease(x, .08, .30) - _ease(x, .42, .62)) - b * (_ease(x, .42, .62) - _ease(x, .74, .94)))
        return 0, 0.3 * yaw, 0, 0.7 * yaw, d(-2) * (_ease(x, .08, .3) - _ease(x, .74, .94)), 0
    if role == GLANCE:
        k = _ease(x, .12, .36) - _ease(x, .62, .90)
        return 0, side * d(4) * k, d(3) * size[1] * k, side * d(6) * k, d(14) * size[1] * k, 0
    if role == SWAY:
        k = _ease(x, .08, .48) - _ease(x, .52, .94)
        return side * d(2.8) * size[2] * k, 0, 0, 0, 0, -side * d(1.8) * size[2] * k
    if role == TILT:
        k = _ease(x, .14, .40) - _ease(x, .60, .90)
        return 0, 0, 0, -side * d(5) * k, d(-3) * k, -side * d(13) * size[3] * k
    raise ValueError(role)

def pose(M, p, role, x, side, size):
    roll, cyaw, cpitch, hyaw, hpitch, hroll = offsets(role, x, side, size)
    if roll:   # everything but the feet, about the point between the ankles
        P = np.mean([M[f][1] for f in p['feet']], 0); P[0] = 0.0
        M = _turn(M, [i for i in range(len(M)) if i not in p['feet']], _axis([0, 0, 1], roll), P)
    if cyaw or cpitch:
        M = _turn(M, p['upper'], _axis([0, 1, 0], cyaw) @ _axis([1, 0, 0], cpitch), M[p['chest']][1].copy())
    if hyaw or hpitch or hroll:
        L = _axis([0, 1, 0], hyaw) @ _axis([1, 0, 0], hpitch) @ _axis([0, 0, 1], hroll)
        M = _turn(M, (p['head'],) + tuple(p['hair']), L, M[p['head']][1].copy())
    return M

def build(name, objs, idle_keys, breath):
    """-> [(role, frames (F, V, 3) float32, fps)], each exactly as long as the idle, first frame = the idle's first."""
    p = PARTS[name]; side, size = _feel(name)
    idle = ec.smooth_loop(idle_keys, int(round(breath * FPS))); n = len(idle)
    out = []
    for role in ROLES:
        frames = []
        for f in range(n):
            M = pose(_mats(idle[f]), p, role, f / n, side, size)
            frames.append(np.concatenate([o['verts'] @ R.T + T for o, (R, T) in zip(objs, M)]))
        out.append((role, np.array(frames, np.float32), FPS))
    return out
