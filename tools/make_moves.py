"""Turns clips from Quaternius's Universal Animation Library (public domain, CC0) into sim/moves.bin: how hips, backs and feet move.
Usage: python tools/make_moves.py AnimationLibrary_Godot_Standard.glb sim/moves.bin
The file is in the "Standard" download at https://opengameart.org/content/universal-animation-library. Needs numpy.
Arms are left out, since they hold weapons; sim/Hitbox.cs reads the result and does the rest."""
import json, struct, sys
import numpy as np

FRAMES = 32
CLIPS = ["Pistol_Idle_Loop", "Walk_Loop", "Jog_Fwd_Loop", "Sprint_Loop", "Crouch_Idle_Loop", "Crouch_Fwd_Loop"]
raw = open(sys.argv[1], "rb").read()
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


def quaternion(m):
    w = np.sqrt(np.maximum(0, 1 + m[..., 0, 0] + m[..., 1, 1] + m[..., 2, 2])) / 2
    v = np.stack([m[..., 2, 1] - m[..., 1, 2], m[..., 0, 2] - m[..., 2, 0], m[..., 1, 0] - m[..., 0, 1]], -1) / (4 * w[..., None])
    return np.concatenate([v, w[..., None]], -1)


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


rest = play("A_TPose", np.zeros(1))
hip = (rest("thigh.R")[0] + rest("thigh.L")[0])[0] / 2
SCALE = 0.7725 / (hip[1] - rest("foot.R")[0][0, 1])     # Hip to ankle, theirs to the game's.
out = bytearray(struct.pack("<ii", len(CLIPS), FRAMES))
for name in CLIPS:
    at = np.arange(FRAMES) / FRAMES
    if name != CLIPS[0] and "Idle" not in name:
        # Half way round the cycle, the right foot is on the ground passing under the body.
        fine = np.arange(960) / 960
        pose = play(name, fine)
        way = pose("foot.R")[0][:, 2] - (pose("thigh.R")[0] + pose("thigh.L")[0])[:, 2] / 2
        low = pose("foot.R")[0][:, 1]
        back = np.roll(way, -5) > np.roll(way, 5)
        cross = [i for i in range(960) if way[i - 1] < 0 <= way[i] and back[i] and low[i] < np.median(low)]
        at = at + fine[cross[0]] - 0.5
    pose = play(name, at)
    middle = (pose("thigh.R")[0] + pose("thigh.L")[0]) / 2
    spine = pose("neck")[0] - middle
    spine /= np.linalg.norm(spine, axis=-1, keepdims=True)
    chest = pose("spine.003")[1] @ rest("spine.003")[1].transpose(0, 2, 1)
    yaw = np.arctan2(chest[:, 0, 2], chest[:, 2, 2])
    pelvis = quaternion(pose("hips")[1] @ rest("hips")[1].transpose(0, 2, 1))
    keep = [np.stack([middle[:, 0], (middle[:, 1] - hip[1]), np.zeros(FRAMES)], -1) * SCALE, spine, yaw[:, None], pelvis]
    slopes = []
    for side in "RL":
        ankle = pose(f"foot.{side}")[0]
        foot = (ankle - middle) * SCALE
        foot[:, 1] = (ankle[:, 1] - rest(f"foot.{side}")[0][0, 1]) * SCALE
        pole = pose(f"shin.{side}")[0] - (pose(f"thigh.{side}")[0] + ankle) / 2
        pole /= np.linalg.norm(pole, axis=-1, keepdims=True)
        keep += [foot, pole, quaternion(pose(f"foot.{side}")[1] @ rest(f"foot.{side}")[1].transpose(0, 2, 1))]
        if "Idle" not in name:
            speed = (np.roll(foot[:, 2], -1) - np.roll(foot[:, 2], 1)) / (4 * np.pi / FRAMES)
            slopes.append(np.median(speed[(foot[:, 1] < foot[:, 1].min() + 0.05) & (speed > 0)]))
    # How far a foot on the ground travels per radian of the cycle.
    pace = float(np.mean(slopes)) if slopes else 0.0
    data = np.concatenate(keep, -1).astype("<f4")
    print(f"{name:18} pace {pace:.3f}  bob {np.ptp(keep[0][:, 1]):.3f} mean {keep[0][:, 1].mean():.3f}  lean {np.degrees(np.arctan2(-spine[:, 2], spine[:, 1])).mean():.0f}  yaw +-{np.degrees(np.ptp(yaw)) / 2:.0f}")
    out += struct.pack("<f", pace) + data.tobytes()
open(sys.argv[2], "wb").write(out)
print(data.shape[1], "numbers a frame,", len(out), "bytes")
