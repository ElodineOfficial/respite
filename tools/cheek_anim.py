"""The end of the opening: Rose lays her hand on Zieg's cheek. A new animation (the game has nothing like it), made
from Rose's and Zieg's own field models (DRGN24 submap 758, objects 1 and 2), like the forearm clasp.

Staging: Zieg stands at Rose's local (0, 0, -D), facing her. Rose's right hand goes to his left cheek.
  Reach (clip 8): over 1.3 s her right arm rises and her palm settles on his cheek, fingers up along the side of his
  face towards his ear; she leans in 4 degrees. A beat later he tilts his head 6 degrees into her hand. Then they
  hold, both still breathing, for 3 s (Shack.cs keeps the last frame for as long as her line is on screen).
  Release (clip 9): 1 s, her hand comes back down and he straightens.
The arm: the wrist and elbow are solved each frame (two-bone, elbow down and out to her right), then every arm part
turns from its standing orientation by the smallest rotation that carries its bone there (tools/clasp_anim.py), so
the arm keeps its natural twist. The palm sits on the cheek as his head moves, frame by frame.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import export_cast as ec
from clasp_anim import _n, _axis, _slerp, _smooth, _mats, _arm, _dirs, _pose_arm, _lean

D = 26.0                     # model units between them (Shack.cs: CheekD = D * ActorScale)
FPS = 20.0
REACH_ROLE, RELEASE_ROLE = 8, 9
REACH = (0.1, 1.3); HOLD = 3.0; RELEASE = 1.0
LEAN = np.radians(4.0); TILT = np.radians(6.0); TILT_AT = (1.0, 2.0)
ROSE = dict(right=(14, 1, 8), chest=2, head=9, still=(10, 3, 4, 11, 12, 15, 16))
ZIEG_HEAD, ZIEG_NECK = 7, 7
CHEEK = np.array([5.5, -76.0, -3.0])          # Zieg's left cheek, his head's frame at rest (face at z -8, sides x +-5..8)
CHEEK_OUT = _n(np.array([0.95, 0.0, -0.3]))   # out of the cheek
FINGERS = _n(np.array([0.1, -0.85, 0.55]))    # up the side of his face, towards his ear
PALM_LIFT, PALM_AT = 2.6, 4.5                 # palm half-thickness; palm centre along the hand from the wrist
POLE = _n(np.array([-0.6, 1.0, 0.1]))         # her elbow: down and out to her right

def to_rose(p): return np.array([-p[0], p[1], -p[2] - D])
def dir_to_rose(v): return np.array([-v[0], v[1], -v[2]])

def two_bone(S, W, L1, L2, pole):
    d = W - S; dist = np.linalg.norm(d); u = d / dist
    dist_c = min(dist, (L1 + L2) * 0.999)
    a = (L1 * L1 - L2 * L2 + dist_c * dist_c) / (2 * dist_c); h = np.sqrt(max(0.0, L1 * L1 - a * a))
    p = pole - u * np.dot(pole, u); p = _n(p)
    return S + u * a + p * h, dist / (L1 + L2)

def zieg_pose(M, tilt):
    """Tilt his head about the neck joint towards his left (+x), into her hand."""
    if not tilt: return M
    R, T = M[ZIEG_HEAD]; L = _axis([0, 0, 1], tilt); out = list(M); out[ZIEG_HEAD] = (L @ R, T); return out

def cheek_target(Mz, M0z):
    """Palm centre and finger direction on his cheek, in Rose's frame, following his head."""
    R, T = Mz[ZIEG_HEAD]; R0, T0 = M0z[ZIEG_HEAD]
    Q = R @ R0.T
    c = T + Q @ (CHEEK - T0); o = Q @ CHEEK_OUT; f = Q @ FINGERS
    return to_rose(c + o * PALM_LIFT), dir_to_rose(f)

def build(objs, idle_keys, breaths):
    """objs/idle_keys/breaths: {'Rose': .., 'Zieg': ..}. Returns {name: [(role, frames (F, V, 3), fps)]}."""
    idle = {k: ec.smooth_loop(idle_keys[k], int(round(breaths[k] * FPS))) for k in objs}
    n_reach = int(round((REACH[1] + HOLD) * FPS)) + 1; n_rel = int(round(RELEASE * FPS)) + 1
    out = {k: [] for k in objs}; worst_reach = 0.0
    M0z = _mats(idle['Zieg'][0])
    for role, n, start in ((REACH_ROLE, n_reach, 0), (RELEASE_ROLE, n_rel, n_reach - 1)):
        fr = {k: [] for k in objs}
        for f in range(n):
            t = f / FPS; g = start + f
            if role == REACH_ROLE: w = _smooth(t, *REACH); tilt = TILT * _smooth(t, *TILT_AT)
            else: w = 1 - _smooth(t, 0.0, RELEASE * 0.9); tilt = TILT * (1 - _smooth(t, 0.0, RELEASE * 0.8))
            Mz = zieg_pose(_mats(idle['Zieg'][g % len(idle['Zieg'])]), tilt)
            Mr = _lean(_mats(idle['Rose'][g % len(idle['Rose'])]), ROSE, LEAN * w, 0.0)
            palm, fingers = cheek_target(Mz, M0z)
            chain = ROSE['right']; S, E, W, hd = _arm(Mr, chain)
            L1, L2 = np.linalg.norm(E - S), np.linalg.norm(W - E)
            W2t = palm - fingers * PALM_AT
            E2t, reach = two_bone(S, W2t, L1, L2, POLE); worst_reach = max(worst_reach, reach if w > 0.99 else 0)
            du0, df0, dh0 = _dirs(Mr, chain)
            du = _slerp(du0, _n(E2t - S), w); df = _slerp(df0, _n(W2t - E2t), w); dh = _slerp(dh0, fingers, w)
            E2 = S + L1 * du; W2 = E2 + L2 * df
            Mr = _pose_arm(Mr, chain, E2, W2, dh)
            fr['Rose'].append(np.concatenate([o['verts'] @ R.T + T for o, (R, T) in zip(objs['Rose'], Mr)]))
            fr['Zieg'].append(np.concatenate([o['verts'] @ R.T + T for o, (R, T) in zip(objs['Zieg'], Mz)]))
        for k in objs: out[k].append((role, np.array(fr[k], np.float32), FPS))
    print('cheek: reach uses %.0f%% of her arm' % (worst_reach * 100)); assert worst_reach < 0.98, 'she cannot reach'
    return out
