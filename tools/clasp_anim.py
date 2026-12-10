"""A new field animation for The Shack: the forearm clasp (the Roman / warrior handshake) between Rose and Shirley.

The game has no such animation; this makes one from the two field models' own parts (DRGN24: Rose submap 758,
Shirley = Miranda's submap 986, object 1 of each).

How the game's field animations work, and what that allows: every part is placed on its own (rotation
Rz.Ry.Rx in 1/4096 turns plus a translation, relative to the model's origin). Limb parts are bones: each extends
along its local +x from its joint, and its translation *is* that joint (shoulder, elbow, wrist; checked: every upper
arm's +x points exactly at its elbow). Models face their local -z, and the character's right is local -x.

The clasp (right forearm to right forearm):
  Staging: Shirley stands at Rose's local (SX, 0, -D), facing her: D = 34, SX = -8 (a little to Rose's right, so
  their right shoulders line up, as people do for this grip). The field places them (Shack.cs) from these numbers.
  Pose: elbows just below the shoulders, the two forearms level and side by side between them, each hand
  past the end of its own forearm and onto the other's, just below the elbow, turned in to close round it. The
  elbows are found on their shoulder spheres so the elbow-to-elbow span is the forearms' length plus the grip.
  Every arm part turns from its standing orientation by the smallest rotation that carries its bone onto the new
  direction, so the arm keeps its natural twist.
  Timing (20 fps, 3 seconds): Rose reaches at 0.25 s, Shirley a beat later; they hold from about 1 s, leaning in
  5 degrees, with a small nod; they let go at 2.35 s and are back at rest by 2.95 s. Underneath, each keeps her own
  breathing idle (the clip starts from the idle's first frame, as the game's idle does).
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from scipy.optimize import minimize
from tmd import read_anim
import export_cast as ec

D, SX = 34.0, -8.0
ELBOW_DROP = 2.0   # elbows this far below the shoulders: forearms nearly at shoulder height, as the classic clasp is
FPS, SECONDS = 20.0, 3.0
ROLE = 4
PARTS = {   # right arm (upper, fore, hand), left arm, chest (lean pivot), head, lower-body parts that don't lean
    'Rose': dict(right=(14, 1, 8), left=(13, 0, 7), chest=2, head=9, still=(10, 3, 4, 11, 12, 15, 16)),
    'Shirley': dict(right=(12, 1, 6), left=(11, 0, 5), chest=2, head=7, still=(8, 3, 4, 9, 10, 13, 14)),
}
REACH = {'Rose': (0.25, 0.95), 'Shirley': (0.35, 1.00)}
RELEASE = (2.35, 2.95)
LEAN = np.radians(5.0); NOD = np.radians(7.0); NOD_AT = (1.15, 1.75)

def _n(v): return v / np.linalg.norm(v)
def _minrot(a, b):
    a = _n(a); b = _n(b); v = np.cross(a, b); c = float(np.dot(a, b)); s = np.linalg.norm(v)
    if s < 1e-9: return np.eye(3)
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + K + K @ K * ((1 - c) / s ** 2)
def _axis(axis, ang):
    a = _n(np.asarray(axis, float)); K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + np.sin(ang) * K + (1 - np.cos(ang)) * K @ K
def _slerp(a, b, w):
    a = _n(a); b = _n(b); v = np.cross(a, b); s = np.linalg.norm(v); ang = np.arctan2(s, np.dot(a, b))
    return a if s < 1e-9 else _axis(v, ang * w) @ a
def _smooth(t, a, b):
    x = min(1.0, max(0.0, (t - a) / (b - a))); return x * x * (3 - 2 * x)

def _mats(fr):
    return [(ec.rot(*(np.asarray(p[:3], float) * 2 * np.pi / 4096)), np.asarray(p[3:], float)) for p in fr]
def _arm(M, chain):
    u, f, h = chain
    S, E, W = M[u][1], M[f][1], M[h][1]
    return S, E, W, M[h][0] @ np.array([1.0, 0, 0])
def _pose_arm(M, chain, E2, W2, hand):
    u, f, h = chain; S, E, W, hd = _arm(M, chain); out = list(M)
    Q1 = _minrot(E - S, E2 - S); out[u] = (Q1 @ M[u][0], S)
    Q2 = _minrot(Q1 @ (W - E), W2 - E2) @ Q1; out[f] = (Q2 @ M[f][0], E2)
    Q3 = _minrot(Q2 @ hd, hand) @ Q2; out[h] = (Q3 @ M[h][0], W2)
    return out

def _lean(M, parts, ang, nod):
    """Lean the upper body forward by ang about the chest joint (local x axis), and nod the head."""
    P = M[parts['chest']][1].copy(); L = _axis([1, 0, 0], ang); out = list(M)
    for i, (R, T) in enumerate(M):
        if i in parts['still']: continue
        out[i] = (L @ R, P + L @ (T - P))
    if nod:
        h = parts['head']; R, T = out[h]; out[h] = (_axis([1, 0, 0], nod) @ R, T)
    return out

def _to_rose(p): return np.array([-p[0] + SX, p[1], -p[2] - D])        # Shirley's local -> Rose's
def _to_shirley(p): return np.array([-(p[0] - SX), p[1], -(p[2] + D)])
def _flip(v): return np.array([-v[0], v[1], -v[2]])

def _clasp_targets(Mr, Ms, elbow_drop=None, grip=3.5, off=3.4, wrap=0.6):
    """Elbow, wrist and hand direction for each, in her own local space."""
    cr, cs = PARTS['Rose']['right'], PARTS['Shirley']['right']
    Sr, Er0, Wr0, _ = _arm(Mr, cr); Ssl, Es0, Ws0, _ = _arm(Ms, cs); Ss = _to_rose(Ssl)
    L1r, L2r = np.linalg.norm(Er0 - Sr), np.linalg.norm(Wr0 - Er0)
    L1s, L2s = np.linalg.norm(Es0 - Ssl), np.linalg.norm(Ws0 - Es0)
    y = (Sr[1] + Ss[1]) / 2 + (ELBOW_DROP if elbow_drop is None else elbow_drop)
    G = (L2r + L2s) / 2 + grip
    def elbows(q):
        hr = np.sqrt(max(1e-6, L1r ** 2 - (y - Sr[1]) ** 2)); hs = np.sqrt(max(1e-6, L1s ** 2 - (y - Ss[1]) ** 2))
        return (Sr + np.array([hr * np.sin(q[0]), y - Sr[1], -hr * np.cos(q[0])]),
                Ss + np.array([hs * np.sin(q[1]), y - Ss[1], hs * np.cos(q[1])]))
    def cost(q):
        Er, Es = elbows(q); return (np.linalg.norm(Es - Er) - G) ** 2 + 0.02 * (q[0] ** 2 + q[1] ** 2)
    q = minimize(cost, [0.3, -0.3]).x; Er, Es = elbows(q)
    u = _n(Es - Er); p = _n(np.array([-u[2], 0, u[0]]))
    if p[0] < 0: p = -p                          # Shirley's forearm lies to Rose's left of Rose's
    Wr = Er + L2r * _n(Es - Er + p * off); Ws = Es + L2s * _n(Er - Es - p * off)
    hr = _n(_n(Wr - Er) + wrap * p); hs = _n(_n(Ws - Es) - wrap * p)
    return (Er, Wr, hr), (_to_shirley(Es), _to_shirley(Ws), _flip(hs)), np.sqrt(cost(q))

def _dirs(M, chain):
    S, E, W, hd = _arm(M, chain); return _n(E - S), _n(W - E), hd

def build(objs, idle_keys, breaths):
    """objs: {'Rose': parts, 'Shirley': parts}; idle_keys: {name: (K, parts, 6) game keys};
    breaths: {name: seconds per breath of the idle}. Returns {name: (frames (F, V, 3) float32, fps)}."""
    n = int(round(SECONDS * FPS)) + 1
    idle = {k: ec.smooth_loop(idle_keys[k], int(round(breaths[k] * FPS))) for k in objs}
    frames = {k: [] for k in objs}; worst = 0.0
    for f in range(n):
        t = f / FPS
        held = {k: _smooth(t, *REACH[k]) * (1 - _smooth(t, *RELEASE)) for k in objs}
        lean = LEAN * max(held.values())
        nod = NOD * np.sin(np.pi * min(1, max(0, (t - NOD_AT[0]) / (NOD_AT[1] - NOD_AT[0]))))
        M = {k: _lean(_mats(idle[k][f % len(idle[k])]), PARTS[k], lean, nod) for k in objs}
        tr, ts, err = _clasp_targets(M['Rose'], M['Shirley']); worst = max(worst, err)
        for k, target in (('Rose', tr), ('Shirley', ts)):
            chain = PARTS[k]['right']; w = held[k]
            S, E, W, hd = _arm(M[k], chain)
            du0, df0, dh0 = _dirs(M[k], chain)
            E2t, W2t, h2t = target
            du1, df1 = _n(E2t - S), _n(W2t - E2t)
            du, df, dh = _slerp(du0, du1, w), _slerp(df0, df1, w), _slerp(dh0, h2t, w)
            E2 = S + np.linalg.norm(E - S) * du; W2 = E2 + np.linalg.norm(W - E) * df
            Mk = _pose_arm(M[k], chain, E2, W2, dh)
            frames[k].append(np.concatenate([o['verts'] @ R.T + T for o, (R, T) in zip(objs[k], Mk)]))
    assert worst < 0.5, 'the clasp does not close: %.2f' % worst
    return {k: (np.array(v, np.float32), FPS) for k, v in frames.items()}
