"""Turns recordings of real people walking, running, stopping, turning and stepping aside into sim/moves.bin.
Usage: python tools/make_moves.py cmu_2020_dfe3e9e0.h5 sim/moves.bin FOLDER_OF_JSON

The recordings are from the Carnegie Mellon motion capture database, mocap.cs.cmu.edu, as fitted to one skeleton by DeepMind's dm_control:
https://storage.googleapis.com/dm_control/cmu_2020_dfe3e9e0.h5.
The folder holds Mixamo's Rifle 8-Way Locomotion Pack, downloaded as .fbx and read by tools/read_fbx.gd: every steady walk, run, sprint
and crouch, and standing and kneeling, with a rifle in the hands. Sprinting straight ahead is a bought recording, one stride of which
tools/read_bvh.py puts in the same folder as "bought sprint forward.json". Needs numpy and h5py. Arms are left out, since they hold weapons; sim/Moves.cs and sim/Hitbox.cs read the result and do the rest."""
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


def turn(q):
    x, y, z, w = np.moveaxis(q, -1, 0)
    return np.stack([np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], -1),
                     np.stack([2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], -1),
                     np.stack([2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1)], -2)


def quaternion(m):
    """Of turns, x y z w, with the nearest one for a matrix that is slightly off."""
    out = []
    for t in m:
        k = np.array([[t[0, 0] - t[1, 1] - t[2, 2], 0, 0, 0], [t[1, 0] + t[0, 1], t[1, 1] - t[0, 0] - t[2, 2], 0, 0],
                      [t[2, 0] + t[0, 2], t[2, 1] + t[1, 2], t[2, 2] - t[0, 0] - t[1, 1], 0], [t[2, 1] - t[1, 2], t[0, 2] - t[2, 0], t[1, 0] - t[0, 1], np.trace(t)]])
        q = np.linalg.eigh(k)[1][:, -1]
        out.append(q if q[3] >= 0 else -q)
    return np.array(out)


# ---- Recordings ----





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


data = [None, None] + [describe(t, people[t.who], lean) for t in takes]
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
FLIP = np.ones(40)
FLIP[[0, 3, 7, 8, 11, 12, 34, 36]] = -1


def mirrored(d):
    d = d * FLIP
    legs = d[:, 14:34] * np.tile([-1, 1, 1, -1, 1, 1, 1, -1, -1, 1], 2)
    d[:, 14:34] = np.roll(legs, 10, 1)
    d[:, [38, 39]] = d[:, [39, 38]]
    d[:, 37] = (d[:, 37] + 0.5) % 1
    return d


# ---- Going with a rifle in the hands ----

def rifle(name, fast=0, calmer=1.0):
    """One stride of somebody who carries a rifle, as a loop that suits the game going this fast, or of them standing still. Seen from the hips, which such people keep turned aside from where they go."""
    d = json.load(open(f"{sys.argv[3]}/{name}.json"))
    bone = {n.split("_", 1)[1]: i for i, n in enumerate(d["bones"])}
    f, still = np.array(d["frames"]).reshape(len(d["frames"]), -1, 7), np.array(d["rest"])
    count = len(f) - 1
    p, r, rest = f[:count, :, :3], turn(f[:count, :, 3:]), turn(still[:, 3:])
    bend = lambda a, b: np.linalg.norm(still[bone[a], :3] - still[bone[b], :3])
    scale = HIP / (bend("RightUpLeg", "RightLeg") + bend("RightLeg", "RightFoot"))
    travel = (f[-1, bone["Hips"], :3] - f[0, bone["Hips"], :3]) * [1, 0, 1]
    pace = np.linalg.norm(travel) / d["length"] * scale
    down = []
    for side in ("Right", "Left"):
        ball = p[:, bone[side + "ToeBase"]]
        high = ball[:, 1] - ball[:, 1].min()
        ahead = np.roll(ball, -1, 0) - np.roll(ball, 1, 0)
        ahead[[0, -1]] += travel
        on = (np.linalg.norm(ahead, axis=1) * 15 * scale < 0.45 * pace) & (high * scale < 0.07)
        # Each foot comes down once a stride, whatever a rolling heel makes of it.
        for gap in range(1, 5):
            for i in range(count):
                if on[i - 1] and not on[i] and on[(i + gap) % count]: on[[(i + k) % count for k in range(gap)]] = True
        down.append(on)
    # On the spot, as the camera beside them would see it, and turned to face the way the hips do.
    p = p - (np.arange(count) / count)[:, None, None] * travel
    across = unit(((p[:, bone["LeftUpLeg"]] - p[:, bone["RightUpLeg"]]) * [1, 0, 1]).mean(0))
    hips = np.arctan2(-across[2], across[0])
    own = np.diag([-1.0, 1, -1]) @ about_up(-hips)
    p = (p @ own.T) * scale
    way = unit(own @ travel) if fast else np.array([0, 0, -1.0])
    # How quickly the game takes these steps. Going slower than the recording, steps get both slower and shorter.
    asks = fast / (1.1 + 0.25 * min(1, fast / 6))
    quick = np.clip((fast / asks) ** 0.2, 0.85, 1.3) if fast else 1
    beat = 2 / d["length"] * (np.sqrt(fast / pace) * calmer if fast else 1)
    frames = int(round(2 * RATE * quick / beat)) if fast else int(round(RATE * d["length"]))
    def again(x):
        """The same loop in another number of frames, through a smooth curve."""
        shape, x = x.shape[1:], np.fft.rfft(x.reshape(count, -1), axis=0)
        k, t = np.arange(len(x)), np.arange(frames)[:, None] / frames
        weight = np.where((k == 0) | (2 * k == count), 1, 2) / count
        return (np.exp(2j * np.pi * t * k) @ (x * weight[:, None])).real.reshape(frames, *shape)
    at = lambda b: again(p[:, bone[b]])
    def turned(b):
        m = own @ r[:, bone[b]] @ rest[bone[b]].T @ np.diag([-1.0, 1, -1])
        u, _, v = np.linalg.svd(again(m))
        return u @ v
    hip = (at("RightUpLeg") + at("LeftUpLeg")) / 2
    root = hip.mean(0) * [1, 0, 1]
    floor = min(p[:, bone[s + "Foot"], 1].min() for s in ("Right", "Left"))
    chest = turned("Spine2")
    # Which way the shoulders are turned on the whole is up to how the weapon is held; only their swing is kept.
    face = np.arctan2(*(-(chest @ [0, 0, -1.0]).mean(0)[[0, 2]]))
    middle = hip - root
    middle[:, 1] = hip[:, 1] - floor - HIP
    keep = [middle, unit(at("Neck") - hip), quaternion(about_up(-face) @ chest), quaternion(turned("Hips"))]
    feet = []
    for side in ("Right", "Left"):
        ankle = at(side + "Foot")
        foot = ankle - root
        foot[:, 1] = np.maximum(0, ankle[:, 1] - floor)
        sole = turned(side + "Foot")
        knee = unit(at(side + "Leg") - (at(side + "UpLeg") + ankle) / 2 - 0.03 * sole[:, :, 2])
        feet.append(foot @ way)
        # As far along the way as the ground goes by in this many frames, before the game stretches it again.
        if fast: foot += np.outer(feet[-1], way) * (asks * frames / RATE / (pace * d["length"]) - 1)
        keep += [foot, knee, quaternion(sole)]
    if not fast:
        # Standing, the eyes are where the game's camera is.
        if "crouching" not in name: middle[:, 1] -= middle[:, 1].mean() + 0.01
        print(f"{name}: {frames} frames standing; hips turned {np.degrees(hips):.0f}, {middle[:, 1].mean():.2f} from straight; feet {keep[4].mean(0).round(2)} {keep[7].mean(0).round(2)}")
        return np.concatenate(keep + [np.zeros((frames, 4)), np.ones((frames, 2))], 1)
    going = np.broadcast_to([way[0] * asks, -way[2] * asks, 0], (frames, 3))
    # A foot comes down when sim/Steps.cs says so, and the other half a stride later.
    lands = []
    for side, on in enumerate(down):
        starts = [i for i in range(count) if on[i] and not on[i - 1]]
        lands.append((starts[0] / count - 0.5 * side) if starts else None)
    a, b = (lands + [None])[:2]
    lands_at, t = 0.25 - 0.075 * way[2] * min(1, fast / 4), np.arange(frames) / frames
    # Recorded steps are not quite even. The count goes a little faster through the short one, so that both feet land on it.
    late = ((b - a + 0.5) % 1 - 0.5 if a is not None and b is not None else 0)
    first, other = b if a is None else a, 0.5 + late
    since = (t - first) % 1
    phase = (lands_at + np.where(since < other, since / other * 0.5, 0.5 + (since - other) / (1 - other) * 0.5)) % 1
    on = np.stack([again(x[:, None].astype(float))[:, 0] > 0.5 for x in down], 1).astype(float)
    print(f"{name}: {frames} frames for {fast:.1f} m/s, recorded at {pace:.2f}; {2 * RATE * quick / frames:.2f} steps a second; hips turned {np.degrees(hips):.0f}, shoulders {np.degrees(face):.0f} from them; feet down {on.mean(0).round(2)}; hips {middle[:, 1].min():.2f} to {middle[:, 1].max():.2f}; ankles up to {max(k[:, 1].max() for k in (keep[4], keep[7])):.2f}")
    return np.concatenate(keep + [going, phase[:, None], on], 1)


def hop(high=0.55):
    """A jump on the spot with a rifle in the hands, put together from its going up and its coming down. The body stays level and the legs are drawn up under it, as the game moves it."""
    up, down = (json.load(open(f"{sys.argv[3]}/jump {way}.json")) for way in ("up", "down"))
    whole = dict(up, frames=up["frames"][:-1] + down["frames"])
    whole["length"] = (len(whole["frames"]) - 1) / 30
    json.dump(whole, open(f"{sys.argv[3]}/jump whole.json", "w"))
    d = rifle("jump whole")
    d[:, 1] -= d[0, 1] + 0.01
    bone = {n.split("_", 1)[1]: i for i, n in enumerate(up["bones"])}
    toes = np.array(whole["frames"]).reshape(len(whole["frames"]), -1, 7)[:-1, [bone["RightToeBase"], bone["LeftToeBase"]], 1].min(1)
    air = np.flatnonzero(toes > toes.min() + 0.03) * len(d) / len(toes)
    a, b = air[0] - 0.5, air[-1] + 0.5
    d[:, 37] = (np.arange(len(d)) - a) / (b - a)
    # They draw their legs up higher than such a low jump takes.
    flies = (d[:, 37] > 0) & (d[:, 37] < 1)
    d[flies, 15] *= high
    d[flies, 25] *= high
    d[:, 38:40] = ~flies[:, None]
    print(f"jump on the spot: {len(d)} frames, in the air from {a:.0f} to {b:.0f}, feet up to {d[:, [15, 25]].max():.2f}, hips down to {d[:, 1].min():.2f}")
    return d[max(0, int(a) - 2):]


WAYS = [("forward", 1), ("forward left", 0.95), ("forward right", 0.95), ("left", 0.9), ("right", 0.9), ("backward", 0.75), ("backward left", 0.82), ("backward right", 0.82)]
tall_loops = [rifle(f"{gait} {way}", speed * share, calmer=calmer) for gait, speed, calmer in (("walk", 2.0, 1), ("run", 4.2, 0.85)) for way, share in WAYS]
tall_loops += [rifle("bought sprint forward", 6.0)] + [rifle(f"sprint {way}", 6.0 * share, calmer=0.9) for way, share in WAYS[1:3]]
low_loops = [rifle(f"walk crouching {way}", 1.8 * share, calmer=1.15) for way, share in WAYS]
print(len(tall_loops), "loops standing and", len(low_loops), "bent low")

for t, d in zip(takes, data[2:]):
    s = np.hypot(d[:, 34], d[:, 35])
    print(f"{t.name} {len(d):4} frames  {s.min():.1f}-{s.max():.1f} m/s  hips {d[:, 1].min():.2f} to {d[:, 1].max():.2f}  feet down {d[:, 38].mean():.2f} {d[:, 39].mean():.2f}")
data = [rifle("idle"), rifle("idle crouching")] + tall_loops + low_loops + data[2:]
lows, jumps = (sum(t.who.endswith(k) for t in takes) for k in ("low", "jump"))
# The last of the jumps, which is where sim/Moves.cs looks for it.
data.insert(len(data) - lows, hop())
frames = np.concatenate(data)
assert np.abs(frames).max() < 8 and np.isfinite(frames).all()
with open(sys.argv[2], "wb") as out:
    out.write(struct.pack("<iiiiii", len(data), lows, jumps + 1, len(tall_loops), len(low_loops), frames.shape[1]) + np.array([len(d) for d in data], "<i4").tobytes() + np.round(frames * 4000).astype("<i2").tobytes())
print(len(frames), "frames of", frames.shape[1], "numbers")
