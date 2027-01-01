"""Turns recordings of real people walking, running, stopping, turning and stepping aside into sim/moves.bin.
Usage: python tools/make_moves.py cmu_2020_dfe3e9e0.h5 AnimationLibrary_Godot_Standard.glb sim/moves.bin

The recordings are from the Carnegie Mellon motion capture database, mocap.cs.cmu.edu, as fitted to one skeleton by DeepMind's dm_control:
https://storage.googleapis.com/dm_control/cmu_2020_dfe3e9e0.h5. Standing ready and kneeling are clips from Quaternius's
Universal Animation Library (public domain), in the "Standard" download at https://opengameart.org/content/universal-animation-library.
Needs numpy and h5py. Arms are left out, since they hold weapons; sim/Moves.cs and sim/Hitbox.cs read the result and do the rest."""
import json, struct, sys
import h5py
import numpy as np

HIP = 0.822        # Hip to ankle, in the game.
RATE = 100 / 3      # Frames a second.

# Which recordings, by person: walks, jogs, runs, starts, stops, turns, backward and sideways steps.
TAKES = {
    "008": [1, 2, 5, 6, 8, 9], "016": [8, *range(17, 47), *range(48, 55), 57], "035": [1, 2, 3, 17, 18, 20, 22, 24, 26], "009": [1, 2, 4, 6, 8, 10],
    "127": [3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 20], "139": [10, 11, 12, 13], "143": [1, 2, 3, 4, 14, 29, 32, 39, 40, 42],
    "069": [1, 3, 4, 5, 16, 18, 50, 51, 53, 54, 56, 57, 59, 60, 62, 65],
    # Jumps: on the spot, forward and at a run. Only the jump itself is kept.
    "016 jump": [1, 2, 3, 4, 5, 6, 7, 9, 10], "013 jump": [39, 40], "075 jump": [2, 3], "049 jump": [4, 5],
    # Bent low, for crouching. These have to come last.
    "139 low": [14, 15], "078 low": [21, 22, 25, 26, 27, 28, 29, 30, 32, 33], "108 low": [23], "143 low": [39],
}
# Where each body is in the file.
AT = dict(root=0, thigh_l=1, shin_l=2, foot_l=3, toes_l=4, thigh_r=6, shin_r=7, foot_r=8, toes_r=9, thorax=12, neck=13)


def unit(v): return v / np.linalg.norm(v, axis=-1, keepdims=True)


# ---- Quaternius's clips ----

raw = open(sys.argv[2], "rb").read()
size = struct.unpack("<I", raw[12:16])[0]
doc, body = json.loads(raw[20:20 + size]), raw[28 + size:]
nodes = doc["nodes"]
above = {c: i for i, n in enumerate(nodes) for c in n.get("children", [])}
named = {n.get("name", ""): i for i, n in enumerate(nodes)}


def numbers(i):
    a = doc["accessors"][i]
    v = doc["bufferViews"][a["bufferView"]]
    assert a["componentType"] == 5126
    wide = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}[a["type"]]
    return np.frombuffer(body, "<f4", a["count"] * wide, v.get("byteOffset", 0) + a.get("byteOffset", 0)).reshape(-1, wide).astype(float)


def turn(q):
    x, y, z, w = np.moveaxis(q, -1, 0)
    return np.stack([np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], -1),
                     np.stack([2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], -1),
                     np.stack([2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1)], -2)


# The library faces +Z; the game faces -Z.
ABOUT = np.diag([-1.0, 1, -1])


def play(name, at):
    """Where every bone is, at these shares of the clip."""
    clip = next(a for a in doc["animations"] if a["name"] == name)
    long = max(doc["accessors"][s["input"]]["max"][0] for s in clip["samplers"])
    local = [[np.tile(np.array(n.get(k, d), float), (len(at), 1)) for k, d in (("translation", [0, 0, 0]), ("rotation", [0, 0, 0, 1]))] for n in nodes]
    for c in clip["channels"]:
        kind = {"translation": 0, "rotation": 1}.get(c["target"]["path"])
        if kind is None: continue
        s = clip["samplers"][c["sampler"]]
        when, what = numbers(s["input"])[:, 0], numbers(s["output"]).copy()
        if kind == 1:
            for i in range(1, len(what)):
                if what[i] @ what[i - 1] < 0: what[i] *= -1
        now = np.stack([np.interp(at % 1 * long, when, what[:, k]) for k in range(what.shape[1])], -1)
        local[c["target"]["node"]][kind] = now / np.linalg.norm(now, axis=-1, keepdims=True) if kind else now
    done = {}

    def world(i):
        if i not in done:
            p, r = local[i][0], turn(local[i][1])
            if i in above:
                pp, pr = world(above[i])
                p, r = pp + np.einsum("fij,fj->fi", pr, p), pr @ r
            done[i] = p, r
        return done[i]

    return lambda bone: (world(named["DEF-" + bone])[0] @ ABOUT.T, ABOUT @ world(named["DEF-" + bone])[1] @ ABOUT.T)


def quaternion(m):
    """Of turns, x y z w, with the nearest one for a matrix that is slightly off."""
    out = []
    for t in m:
        k = np.array([[t[0, 0] - t[1, 1] - t[2, 2], 0, 0, 0], [t[1, 0] + t[0, 1], t[1, 1] - t[0, 0] - t[2, 2], 0, 0],
                      [t[2, 0] + t[0, 2], t[2, 1] + t[1, 2], t[2, 2] - t[0, 0] - t[1, 1], 0], [t[2, 1] - t[1, 2], t[0, 2] - t[2, 0], t[1, 0] - t[0, 1], np.trace(t)]])
        q = np.linalg.eigh(k)[1][:, -1]
        out.append(q if q[3] >= 0 else -q)
    return np.array(out)


def clip(name):
    """Somebody standing or kneeling, as a loop."""
    frames = 32
    rest, pose = play("A_TPose", np.zeros(1)), play(name, np.arange(frames) / frames)
    hip = (rest("thigh.R")[0] + rest("thigh.L")[0])[0] / 2
    scale = HIP / (hip[1] - rest("foot.R")[0][0, 1])
    middle = (pose("thigh.R")[0] + pose("thigh.L")[0]) / 2
    turned = lambda bone: quaternion(pose(bone)[1] @ rest(bone)[1].transpose(0, 2, 1))
    keep = [np.stack([middle[:, 0], middle[:, 1] - hip[1], np.zeros(frames)], -1) * scale, unit(pose("neck")[0] - middle), turned("spine.003"), turned("hips")]
    for side in "RL":
        ankle = pose(f"foot.{side}")[0]
        foot = (ankle - middle) * scale
        foot[:, 1] = (ankle[:, 1] - rest(f"foot.{side}")[0][0, 1]) * scale
        keep += [foot, unit(pose(f"shin.{side}")[0] - (pose(f"thigh.{side}")[0] + ankle) / 2 + [0, 0, -0.04]), turned(f"foot.{side}")]
    return np.concatenate(keep + [np.zeros((frames, 4)), np.ones((frames, 2))], 1)


def stride(name, quicker=1.0, shorter=1.35, dwell=0.0, flatter=1.0, under=None):
    """A looping clip of going ahead on the spot, as one whole stride with how fast the ground passes under it. Played slower by "quicker", which sim/Steps.cs makes up for."""
    clip_ = next(a for a in doc["animations"] if a["name"] == name)
    long = max(doc["accessors"][s["input"]]["max"][0] for s in clip_["samplers"])
    frames = int(round(long * RATE * quicker))
    # The library runs in bounds, a foot barely touching down before it is off again. Time is taken from the flight and given to the footfall.
    at = np.arange(frames) / frames
    if dwell:
        first = []
        stride(name, quicker, shorter, 0, 1, first)
        at = (at + dwell * np.sin(4 * np.pi * (at - first[0] + 0.25)) / (4 * np.pi)) % 1
    rest, pose = play("A_TPose", np.zeros(1)), play(name, at)
    hip = (rest("thigh.R")[0] + rest("thigh.L")[0])[0] / 2
    scale = HIP / (hip[1] - rest("foot.R")[0][0, 1])
    middle = (pose("thigh.R")[0] + pose("thigh.L")[0]) / 2
    root = middle.mean(0) * [1, 0, 1]
    turned = lambda bone: quaternion(pose(bone)[1] @ rest(bone)[1].transpose(0, 2, 1))
    hips = (middle - root) * scale
    hips[:, 1] -= hip[1] * scale
    keep = [hips, unit(pose("neck")[0] - middle), turned("spine.003"), turned("hips")]
    down, pace = [], []
    for side in "RL":
        ankle, toe = pose(f"foot.{side}")[0], pose(f"toe.{side}")[0]
        foot = (ankle - root) * scale
        foot[:, 1] = np.maximum(0, (ankle[:, 1] - rest(f"foot.{side}")[0][0, 1]) * scale)
        keep += [foot, unit(pose(f"shin.{side}")[0] - (pose(f"thigh.{side}")[0] + ankle) / 2 + [0, 0, -0.04]), turned(f"foot.{side}")]
        low = (toe[:, 1] - toe[:, 1].min()) * scale
        back = (np.roll(foot[:, 2], -1) - np.roll(foot[:, 2], 1)) * RATE / 2
        on = (low < 0.035) & (back > 0.3 * back.max())
        down.append(on)
        pace.append(np.median(back[on]))
    speed = float(np.mean(pace))
    # Half way through a stride, the right foot is on the ground passing under the body.
    right = keep[4][:, 2]
    under_ = under
    under = [i for i in range(frames) if down[0][i] and right[i - 1] < 0 <= right[i]]
    if under_ is not None: under_.append(under[0] / frames); return None
    phase = (0.5 + (np.arange(frames) - under[0]) / frames) % 1
    print(f"{name}: {frames} frames, {speed:.2f} m/s on the spot, right foot down {down[0].mean():.2f}, left {down[1].mean():.2f}, under the body at {under}, hips {hips[:, 1].min():.2f} to {hips[:, 1].max():.2f}, leaning {np.degrees(np.arctan2(-keep[1][:, 2], keep[1][:, 1])).mean():.0f} degrees")
    # The recorded people are slower than the game's, and sim/Steps.cs asks for less than it wants. This clip goes as fast as the game does.
    # Steps are made longer again for how much faster the body goes than the clip says, so they are kept that much shorter here: feet then pass under the body as fast as the ground does.
    for foot in (keep[4], keep[7]): foot[:, 2] /= shorter
    # It also leaps: hips rising and falling a hand's breadth and heels thrown up behind. Someone running under a rifle and a pack stays nearer the ground.
    keep[0][:, 1] = keep[0][:, 1].max() + (keep[0][:, 1] - keep[0][:, 1].max()) * flatter
    for foot in (keep[4], keep[7]): foot[:, 1] *= 0.5 + 0.5 * flatter
    return np.concatenate(keep + [np.zeros((frames, 1)), np.full((frames, 1), speed / shorter), np.zeros((frames, 1)), phase[:, None], np.stack(down, 1).astype(float)], 1)


# ---- Recordings ----





def kneel(d):
    """Sitting on the heel, the way people kneel to shoot: right knee and toes on the ground, left foot flat ahead. The clip only gives the small movements."""
    small = (d - d.mean(0)) * 0.6
    q = lambda x, y, z: quaternion((about_up(np.array([y])) @ np.array([[1, 0, 0], [0, np.cos(x), -np.sin(x)], [0, np.sin(x), np.cos(x)]]) @ np.array([[np.cos(z), -np.sin(z), 0], [np.sin(z), np.cos(z), 0], [0, 0, 1]])))[0]
    at = d.mean(0)
    at[:3] = 0, -0.45, 0
    at[10:14] = q(-0.12, 0, -0.05)
    at[14:24] = np.r_[0.13, 0.085, 0.24, unit(np.array([0.42, -0.55, -0.8])), q(-1.15, -0.1, 0)]
    at[24:34] = np.r_[-0.13, 0, -0.31, unit(np.array([-0.2, 0.9, -0.4])), q(0, 0.12, 0)]
    small[:, 14:] = 0
    return small + at


def smooth(x, s):
    """A running average, carried straight on at both ends so that walking on is not mistaken for stopping."""
    r = int(s * 4) + 1
    k = np.exp(-0.5 * (np.arange(-r, r + 1) / s) ** 2)
    before = 2 * x[0] - x[np.minimum(np.arange(r, 0, -1), len(x) - 1)]
    after = 2 * x[-1] - x[np.maximum(len(x) - 2 - np.arange(r), 0)]
    y = np.concatenate([before, x, after])
    return np.stack([np.convolve(c, k / k.sum(), "valid") for c in y.T], 1)


def about_up(yaw):
    c, s, o = np.cos(yaw), np.sin(yaw), 0 * yaw
    return np.stack([np.stack([c, o, s], -1), np.stack([o, o + 1, o], -1), np.stack([-s, o, c], -1)], -2)


def average(m):
    u, _, v = np.linalg.svd(m.mean(0))
    return u @ np.diag([1, 1, np.sign(np.linalg.det(u @ v))]) @ v


def pace_of(x): return np.linalg.norm(np.gradient(x, 1 / RATE, axis=0), axis=1)


class Take:
    def __init__(self, store, name, who):
        walker = store[name]["walkers/walker_0"]
        self.p = walker["body_positions"][:].T.reshape(-1, 31, 3).astype(float)
        q = walker["body_quaternions"][:].T.reshape(-1, 31, 4).astype(float)
        self.name, self.who, self.hip = name, who, (self.of("thigh_l") + self.of("thigh_r")) / 2
        across = unit((self.of("thigh_r") - self.of("thigh_l")) * [1, 1, 0])
        self.ahead = unit(smooth(np.stack([-across[:, 1], across[:, 0], 0 * across[:, 0]], 1), 5))
        # Where the body as a whole goes, without the sway of single steps.
        self.root = smooth(self.hip, 5) * [1, 1, 0]
        f = self.ahead
        self.own = np.stack([np.stack([f[:, 1], -f[:, 0], 0 * f[:, 0]], 1), np.broadcast_to([0, 0, 1.0], f.shape), -f], 1)
        r = turn(q[..., [1, 2, 3, 0]])
        self.turned = {b: self.own @ r[:, AT[b]] for b in ("root", "thorax", "foot_l", "foot_r")}

    def of(self, bone): return self.p[:, AT[bone]]
    def inside(self, v): return np.einsum("fij,fj->fi", self.own, v)


def describe(t, level, lean):
    scale = HIP / (np.linalg.norm(t.p[0, 1] - t.p[0, 2]) + np.linalg.norm(t.p[0, 2] - t.p[0, 3]))
    floor = min(np.percentile(t.of("foot_" + s)[:, 2], 4) for s in "rl")
    hips = t.inside(t.hip - t.root) * scale
    hips[:, 1] = (t.hip[:, 2] - floor) * scale - HIP
    keep = [hips, unit(t.inside(t.of("neck") - t.hip)) @ lean.T, quaternion(t.turned["thorax"] @ level["thorax"].T), quaternion(t.turned["root"] @ level["root"].T)]
    going = np.gradient(t.root, 1 / RATE, axis=0) * scale
    speed = np.linalg.norm(going, axis=1)
    down = []
    for s in "rl":
        ankle, ball = t.of("foot_" + s), t.of("toes_" + s)
        foot = t.inside(ankle - t.root) * scale
        foot[:, 1] = np.maximum(0, (ankle[:, 2] - floor) * scale)
        sole = t.turned["foot_" + s] @ level["foot_" + s].T
        keep += [foot, unit(t.inside(t.of("shin_" + s) - (t.of("thigh_" + s) + ankle) / 2) - 0.03 * sole[:, :, 2]), quaternion(sole)]
        on = (pace_of(ball) < np.maximum(0.9, 0.35 * speed / scale)) & (ball[:, 2] < np.percentile(ball[:, 2], 4) + 0.06)
        for i in range(1, len(on) - 1):
            if on[i - 1] == on[i + 1]: on[i] = on[i - 1]
        down.append(on)
    # Which foot is ahead along the way the body goes tells where in a stride it is.
    way = unit(smooth(np.where(speed[:, None] > 0.2, going, t.ahead), 3))
    x = ((t.of("foot_r") - t.of("foot_l")) * way).sum(1, keepdims=True)
    x = smooth(x - smooth(x, 14), 1.5)
    dx = np.gradient(x, axis=0)
    beat = np.sqrt(smooth(dx ** 2, 8).clip(1e-9) / smooth(x ** 2, 8).clip(1e-9)).clip(0.03)
    phase = np.arctan2(x, dx / beat) / (2 * np.pi) % 1
    yaw = np.unwrap(np.arctan2(-t.ahead[:, 0], t.ahead[:, 1]))
    going = t.inside(going)
    return np.concatenate(keep + [going[:, [0]], -going[:, [2]], np.gradient(yaw, 1 / RATE)[:, None], phase, np.stack(down, 1)], 1)


store = h5py.File(sys.argv[1], "r")
takes = [Take(store, f"CMU_{who[:3]}_{n:02d}", who) for who, all in TAKES.items() for n in all]
# What level and flat mean for this skeleton, from ordinary walking.
walks = [t for t in takes if t.who in ("008", "016", "035", "069") and pace_of(t.root).mean() < 1.9]
level = {b: average(np.concatenate([t.turned[b] for t in walks])) for b in ("root", "thorax")}
people = {}
for s, who in [(s, who) for s in "lr" for who in ["", *TAKES]]:
    flat = []
    for t in takes:
        if t.who != who and (who or t not in walks): continue
        still = (pace_of(t.of("foot_" + s)) < 0.25) & (pace_of(t.of("toes_" + s)) < 0.25)
        toward = t.inside(t.of("toes_" + s) - t.of("foot_" + s))
        flat.append((about_up(-np.arctan2(-toward[:, 0], -toward[:, 2])) @ t.turned["foot_" + s])[still])
    flat = np.concatenate(flat)
    # Someone who never stood flat gets what holds for the others.
    people.setdefault(who, dict(level))["foot_" + s] = average(flat) if len(flat) > 40 else people[""]["foot_" + s]
back = np.concatenate([unit(t.inside(t.of("neck") - t.hip)) for t in walks]).mean(0)
fix = np.arctan2(-back[2], back[1]) - np.radians(3)
lean = np.array([[1, 0, 0], [0, np.cos(fix), -np.sin(fix)], [0, np.sin(fix), np.cos(fix)]])

def leap(t, d):
    """Cuts a jump out of a recording. In the air the ground is taken to rise with the body, as the game moves it, and the phase tells how far through the flight it is: below 0 before, above 1 after."""
    toes = np.minimum(t.of("toes_l")[:, 2], t.of("toes_r")[:, 2])
    up = np.r_[False, toes > np.percentile(toes, 10) + 0.07, False].astype(int)
    starts, ends = np.flatnonzero(np.diff(up) == 1), np.flatnonzero(np.diff(up) == -1)
    k = max(range(len(starts)), key=lambda k: toes[starts[k]:ends[k]].max())
    a, b = starts[k], ends[k]
    lift = np.zeros(len(d)); lift[a:b] = np.maximum(0, d[a:b, 1])
    lift = np.minimum(lift, np.minimum(d[:, 15], d[:, 25]) + 0.02).clip(0)
    for c in (1, 15, 25): d[:, c] -= lift
    d[:, [15, 25]] = d[:, [15, 25]].clip(0)
    d[:, 37] = (np.arange(len(d)) - a) / (b - a)
    d[a:b, 38:40] = 0
    first, last = max(0, a - 2), min(len(d), b + 26)
    print(f"{t.name} leaves the ground at {a} and lands at {b}, going {d[a:b, 35].mean():.1f} m/s")
    return d[first:last]


data = [clip("Pistol_Idle_Loop"), kneel(clip("Crouch_Idle_Loop"))] + [describe(t, people[t.who], lean) for t in takes]
# Everyone stands straight, with feet under the hips, when they stand still.
for who in TAKES:
    theirs = [d for t, d in zip(takes, data[2:]) if t.who == who]
    still = np.concatenate([d[np.hypot(d[:, 34], d[:, 35]) < 0.15] for d in theirs])
    low, behind = (np.median(still[:, 1]), np.median(still[:, [16, 26]])) if len(still) > 10 and not who.endswith("low") else (-0.02, 0.08)
    print(who, len(still), "standing frames; hips", round(low, 3), "feet behind by", round(behind, 3))
    for d in theirs:
        d[:, 1] += np.clip(-0.008 - low, 0, 0.03)
        d[:, [16, 26]] -= behind - 0.02
data = data[:2] + [leap(t, d) if t.who.endswith("jump") else d for t, d in zip(takes, data[2:])]


# ---- Steady going, as loops ----

# What people in the game keep doing for seconds on end: which way (to the right, ahead) and how fast, as Walker asks for it, and whether bent low.
GAITS = [((0, v), False) for v in (0.9, 1.3, 1.7, 2.6)] + [((0, -v), False) for v in (0.9, 1.3, 1.9)]
GAITS += [((v * np.sin(a), v * np.cos(a)), False) for v in (1.3, 1.8) for a in (0.35, 0.7, np.pi - 0.7, np.pi - 0.35)] + [((v, 0), False) for v in (0.8, 1.4)]
GAITS += [((0, v), True) for v in (0.9, 1.5)] + [((0, -v), True) for v in (0.8, 1.2)] + [((1.5 * np.sin(a), 1.5 * np.cos(a)), True) for a in (0.5, np.pi - 0.5)] + [((0.9, 0), True)]
FLIP = np.ones(40)
FLIP[[0, 3, 7, 8, 11, 12, 34, 36]] = -1


def mirrored(d):
    d = d * FLIP
    legs = d[:, 14:34] * np.tile([-1, 1, 1, -1, 1, 1, 1, -1, -1, 1], 2)
    d[:, 14:34] = np.roll(legs, 10, 1)
    d[:, [38, 39]] = d[:, [39, 38]]
    d[:, 37] = (d[:, 37] + 0.5) % 1
    return d


COUNTS = np.r_[np.full(3, 2), np.full(3, 1.5), np.full(4, 1), np.full(4, 1), np.full(3, 3), np.full(3, 0.3), np.full(4, 0.6), np.full(3, 3), np.full(3, 0.3), np.full(4, 0.6), np.zeros(6)]


def loop(want, low):
    """One whole stride that ends as it began. Straight ahead or back, the second step is the first one mirrored, so even a short recording holds enough."""
    want = np.array(want)
    best = (9e9,)
    for t, d in zip(takes, data[2:]):
        if t.who.endswith("jump") or t.who.endswith("low") != low: continue
        for flip in (False, True):
            e = mirrored(d) if flip else d
            speed = np.gradient(e, axis=0)
            # How hard the feet are thrown about: an even stride is a calm one.
            jolt = np.cumsum(np.r_[0, np.linalg.norm(np.gradient(speed[:, [14, 15, 16, 24, 25, 26]], axis=0), axis=1)])
            for half in ((True,) if want[0] == 0 else (False,)):
                other, span = (mirrored(e), range(8, 24)) if half else (e, range(16, 46))
                fast = np.gradient(other, axis=0)
                for n in span:
                    if len(e) < n + 3: continue
                    i = np.arange(1, len(e) - n - 1)
                    gap = (((other[i + n] - e[i]) * COUNTS) ** 2).sum(1) + 9 * (((fast[i + n] - speed[i]) * COUNTS) ** 2).sum(1)
                    total = np.cumsum(np.vstack([np.zeros(40), e]), 0)
                    square = np.cumsum(np.vstack([np.zeros(40), e ** 2]), 0)
                    mean = (total[i + n] - total[i]) / n
                    vary = ((square[i + n] - square[i]) / n - mean ** 2).clip(0)
                    off = ((mean[:, [34, 35]] - want) ** 2).sum(1)
                    turning = mean[:, 36] ** 2
                    # A stride is a whole round of the phase.
                    steps = np.unwrap(e[:, 37], period=1)
                    round_ = (steps[i + n] - steps[i] - (0.5 if half else 1)) ** 2
                    # Walking, one foot or the other is always down. A stretch where neither is marked is a recording the feet could not be read from.
                    up = np.cumsum(np.r_[0, (e[:, 38] + e[:, 39] < 0.5)])
                    air = (up[i + n] - up[i]) / n
                    rough = (jolt[i + n] - jolt[i]) / n * RATE / (0.6 + np.hypot(*want))
                    cost = 1.2 * rough + (3 * air if want @ want < 2.4 ** 2 else 0) + gap + (12 if want[1] > 4 else 3) * off / (0.3 + want @ want * 0.15) + 0.3 * turning + 0.6 * vary[:, [34, 35]].sum(1) + 40 * round_
                    k = cost.argmin()
                    if cost[k] < best[0]: best = (cost[k], t.name, flip, half, i[k], n, gap[k], mean[k, 34:36], rough[k])
    cost, name, flip, half, i, n, gap, going, _ = best
    d = data[2:][[t.name for t in takes].index(name)]
    e = mirrored(d) if flip else d
    other = mirrored(e) if half else e
    part = e[i:i + n].copy()
    gap_ = e[i] - other[i + n]
    gap_[37:] = 0
    # Heights of feet are left as recorded, so a foot on the ground stays on it.
    gap_[[15, 25]] = 0
    part += gap_ * (np.arange(n)[:, None] / n - 0.5)
    whole = np.concatenate([part, mirrored(part)]) if half else part
    for a, b in ((3, 6), (6, 10), (10, 14), (17, 20), (20, 24), (27, 30), (30, 34)): whole[:, a:b] = unit(whole[:, a:b])
    whole[:, 36] = 0
    # Steady means steady.
    whole[:, 34:36] = whole[:, 34:36].mean(0)
    print(f"{'low ' if low else ''}{want.round(1)} from {name}{' mirrored' if flip else ''} at {i}, {len(whole)} frames going {whole[0, 34:36].round(2)}, cost {cost:.2f}, gap {gap:.2f}, rough {best[-1]:.2f}, in the air {np.mean(whole[:, 38] + whole[:, 39] < 0.5):.2f}")
    return whole, (name, i, n), cost


def slower(d, least):
    """Some were recorded scurrying: three and more small steps a second. The same stride taken slower and longer, as someone in no panic takes it, covering the same ground."""
    k = min(1.5, least / len(d))
    if k <= 1.02: return d
    n = int(round(len(d) * k))
    at = np.arange(n) * len(d) / n
    a, b, t = at.astype(int), (at.astype(int) + 1) % len(d), (at % 1)[:, None]
    out = d[a] * (1 - t) + d[b] * t
    # What turns is kept whole, what counts up is not averaged across its wrap, and a foot is down or not.
    for i, j in ((3, 6), (6, 10), (10, 14), (17, 20), (20, 24), (27, 30), (30, 34)):
        flip = np.sign((d[a, i:j] * d[b, i:j]).sum(1, keepdims=True)) if j - i == 4 else 1
        out[:, i:j] = unit(d[a, i:j] * (1 - t) + d[b, i:j] * flip * t)
    out[:, 37] = (d[a, 37] + ((d[b, 37] - d[a, 37] + 0.5) % 1 - 0.5) * t[:, 0]) % 1
    out[:, 38:40] = d[np.round(at).astype(int) % len(d), 38:40]
    out[:, [14, 16, 24, 26]] *= len(out) / len(d)
    print(f"  taken slower: {len(d)} to {len(out)} frames")
    return out


tall_loops, low_loops, seen = [], [], set()
for want, low in GAITS:
    d, where, cost = loop(want, low)
    # Nobody was recorded going like that. Walker makes do with the nearest.
    if where in seen or cost > 1.5: continue
    seen.add(where)
    # Sidesteps are quick by nature, and were recorded at a fair pace.
    if abs(want[0]) < 0.5: d = slower(d, 28)
    (low_loops if low else tall_loops).append(d)
    # Going left is going right in a mirror.
    if abs(want[0]) > 0.01: (low_loops if low else tall_loops).append(mirrored(d.copy()))
# The recorded people jog slowly and never sprint, and sped up they look it. These two are drawn by hand at the paces the game runs and sprints at.
def timed(d, lands):
    """The stride counted so that the right foot comes down where sim/Steps.cs listens for it."""
    on = d[:, 38] > 0.5
    first = next(i for i in range(len(d)) if on[i] and not on[i - 1])
    d[:, 37] = (lands + (np.arange(len(d)) - first) / len(d)) % 1
    return d


# The library jog bounds along at two long steps a second. Someone running at the game's pace takes nearer three shorter ones: the clip is played quicker and its steps kept shorter to match.
tall_loops.append(timed(stride("Jog_Fwd_Loop", 0.76, 1.57, 0.25, 0.25), 0.825))
# Nobody was recorded backing away in a hurry either. A jog run backwards is close to it: short quick steps onto the toes, with the body more upright.
back = stride("Jog_Fwd_Loop", 0.75)[::-1].copy()
back[:, 3:6] = unit(back[:, 3:6] * [1, 1, 0.3])
back[:, [16, 26]] *= 0.5
back[:, [15, 25]] *= 0.7
back[:, 1] += 0.06
back[:, 35] *= -0.5
back[:, 37] = (1 - back[:, 37]) % 1
tall_loops.append(timed(back, 0.69))
tall_loops.append(timed(stride("Sprint_Loop", 0.95, 1.67, 0, 0.5), 0.825))
print(len(tall_loops), "loops standing and", len(low_loops), "bent low")

for t, d in zip(takes, data[2:]):
    s = np.hypot(d[:, 34], d[:, 35])
    print(f"{t.name} {len(d):4} frames  {s.min():.1f}-{s.max():.1f} m/s  hips {d[:, 1].min():.2f} to {d[:, 1].max():.2f}  feet down {d[:, 38].mean():.2f} {d[:, 39].mean():.2f}")
data = data[:2] + tall_loops + low_loops + data[2:]
frames = np.concatenate(data)
assert np.abs(frames).max() < 8 and np.isfinite(frames).all()
with open(sys.argv[3], "wb") as out:
    out.write(struct.pack("<iiiiii", len(data), *(sum(t.who.endswith(k) for t in takes) for k in ("low", "jump")), len(tall_loops), len(low_loops), frames.shape[1]) + np.array([len(d) for d in data], "<i4").tobytes() + np.round(frames * 4000).astype("<i2").tobytes())
print(len(frames), "frames of", frames.shape[1], "numbers")
