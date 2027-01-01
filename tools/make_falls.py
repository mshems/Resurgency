"""Turns recordings of people being shot into game/falls.bin, which game/scripts/Ragdoll.cs follows until a body is down.
Usage: python tools/make_falls.py FOLDER_OF_JSON game/falls.bin

The folder holds Mixamo's Rifle 8-Way Locomotion Pack, downloaded as .fbx and read by tools/read_fbx.gd. Needs numpy.
For each fall: how many frames, the frame by which the body is down, and then for every frame where the hips are from where they
began, how each of the fourteen pieces is turned, seen by someone whose hips faced -Z at the start."""
import json, struct, sys
import numpy as np

HIP = 0.822    # Hip to ankle, in the game.
# In the order Ragdoll.cs picks from.
FALLS = ["death from the front", "death from front headshot", "death from the back", "death from back headshot", "death from right", "death crouching headshot front"]


def unit(v): return v / np.linalg.norm(v, axis=-1, keepdims=True)


def turn(q):
    x, y, z, w = np.moveaxis(q, -1, 0)
    return np.stack([np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], -1),
                     np.stack([2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], -1),
                     np.stack([2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1)], -2)


def quaternion(m):
    out = []
    for t in m:
        k = np.array([[t[0, 0] - t[1, 1] - t[2, 2], 0, 0, 0], [t[1, 0] + t[0, 1], t[1, 1] - t[0, 0] - t[2, 2], 0, 0],
                      [t[2, 0] + t[0, 2], t[2, 1] + t[1, 2], t[2, 2] - t[0, 0] - t[1, 1], 0], [t[2, 1] - t[1, 2], t[0, 2] - t[2, 0], t[1, 0] - t[0, 1], np.trace(t)]])
        q = np.linalg.eigh(k)[1][:, -1]
        # The same way round as the frame before, so that going from one to the next is short.
        out.append(-q if (q @ out[-1] if out else q[3]) < 0 else q)
    return np.array(out)


def limb(top, joint, end, across, way):
    """Ragdoll.cs's own frames: the limb points down Y, and its elbow or knee turns about X."""
    upper, lower = unit(joint - top), unit(end - joint)
    axis = np.cross(upper, lower) * way
    size = np.linalg.norm(axis, axis=1, keepdims=True)
    axis = across + (axis / np.maximum(size, 1e-6) - across) * np.clip(size * 6 - 0.3, 0, 1)
    def along(d):
        x = unit(axis - d * (axis * d).sum(1, keepdims=True))
        return np.stack([x, -d, np.cross(x, -d)], -1)
    return along(upper), along(lower)


with open(sys.argv[2], "wb") as out:
    out.write(struct.pack("<i", len(FALLS)))
    for name in FALLS:
        d = json.load(open(f"{sys.argv[1]}/{name}.json"))
        bone = {n.split("_", 1)[1]: i for i, n in enumerate(d["bones"])}
        f, still = np.array(d["frames"]).reshape(len(d["frames"]), -1, 7), np.array(d["rest"])
        p, r, rest = f[:, :, :3], turn(f[:, :, 3:]), turn(still[:, 3:])
        reach = lambda a, b: np.linalg.norm(still[bone[a], :3] - still[bone[b], :3])
        scale = HIP / (reach("RightUpLeg", "RightLeg") + reach("RightLeg", "RightFoot"))
        across = unit((p[0, bone["LeftUpLeg"]] - p[0, bone["RightUpLeg"]]) * [1, 0, 1])
        a = np.arctan2(across[2], across[0])
        own = np.diag([-1.0, 1, -1]) @ np.array([[np.cos(a), 0, np.sin(a)], [0, 1, 0], [-np.sin(a), 0, np.cos(a)]])
        at = lambda b: p[:, bone[b]] @ own.T * scale
        turned = lambda b: own @ r[:, bone[b]] @ rest[bone[b]].T @ np.diag([-1.0, 1, -1])
        chest, hips = turned("Spine2"), turned("Hips")
        pieces = [turned("Head"), chest, turned("Spine"), hips]
        for s in ("Right", "Left"): pieces += limb(at(s + "Arm"), at(s + "ForeArm"), at(s + "Hand"), chest[:, :, 0], 1)
        for s in ("Right", "Left"): pieces += [*limb(at(s + "UpLeg"), at(s + "Leg"), at(s + "Foot"), hips[:, :, 0], -1), turned(s + "Foot")]
        middle = (at("RightUpLeg") + at("LeftUpLeg")) / 2
        high = np.maximum(middle[:, 1], at("Neck")[:, 1])
        down = int(np.argmax(high < 0.52))
        print(f"{name}: {len(f)} frames, down by {down}, hips go {(middle[-1] - middle[0]).round(2)}, upright at first {[round(float(x[0, 1, 1]), 2) for x in pieces]}")
        out.write(struct.pack("<ii", len(f), down))
        out.write(np.concatenate([middle - middle[0]] + [quaternion(x) for x in pieces], 1).astype("<f4").tobytes())
