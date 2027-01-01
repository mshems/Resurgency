"""Turns animation clips of a whole person handling a weapon into first-person hands: game/look/clips.bin.
Usage: python tools/make_clips.py game/look/clips.bin pistol_reload=AnimationLibrary_Godot_Standard.glb:Pistol_Reload [name=file.glb:Clip ...]

Each moment keeps how the right hand, and the weapon in it, has moved and turned since the clip began, and where the left hand is from there
as the weapon sees it. game/scripts/Clip.cs reads the result and GunView fits it to the weapon's own magazine and grip. The pistol reload is from Quaternius's Universal
Animation Library (public domain), in the "Standard" download at https://opengameart.org/content/universal-animation-library.
Other skeletons work if their hands are named in HANDS; save FBX files as GLB first. Needs numpy."""
import json, struct, sys
import numpy as np

RATE = 30
HANDS = [("DEF-hand.R", "DEF-hand.L"), ("mixamorig:RightHand", "mixamorig:LeftHand"), ("RightHand", "LeftHand")]
# Clips face +Z; the game faces -Z.
ABOUT = np.diag([-1.0, 1, -1])


def turn(q):
    x, y, z, w = np.moveaxis(q, -1, 0)
    return np.stack([np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], -1),
                     np.stack([2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], -1),
                     np.stack([2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1)], -2)


def back(r):
    """Quaternions, x y z w, from turns of less than half way round, each on the same side as the one before."""
    w = np.sqrt(np.maximum(1e-9, 1 + np.trace(r, axis1=1, axis2=2))) / 2
    q = np.stack([(r[:, 2, 1] - r[:, 1, 2]) / (4 * w), (r[:, 0, 2] - r[:, 2, 0]) / (4 * w), (r[:, 1, 0] - r[:, 0, 1]) / (4 * w), w], -1)
    for i in range(1, len(q)):
        if q[i] @ q[i - 1] < 0: q[i] *= -1
    return q / np.linalg.norm(q, axis=-1, keepdims=True)


def hands(path, name):
    raw = open(path, "rb").read()
    size = struct.unpack("<I", raw[12:16])[0]
    doc, body = json.loads(raw[20:20 + size]), raw[28 + size:]
    nodes = doc["nodes"]
    above = {c: i for i, n in enumerate(nodes) for c in n.get("children", [])}
    named = {n.get("name", ""): i for i, n in enumerate(nodes)}

    def numbers(i):
        a = doc["accessors"][i]
        v = doc["bufferViews"][a["bufferView"]]
        assert a["componentType"] == 5126 and "byteStride" not in v
        wide = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}[a["type"]]
        return np.frombuffer(body, "<f4", a["count"] * wide, v.get("byteOffset", 0) + a.get("byteOffset", 0)).reshape(-1, wide).astype(float)

    clip = next(a for a in doc["animations"] if a["name"] == name)
    long = max(doc["accessors"][s["input"]]["max"][0] for s in clip["samplers"])
    at = np.linspace(0, long, round(long * RATE) + 1)
    local = [[np.tile(np.array(n.get(k, d), float), (len(at), 1)) for k, d in (("translation", [0, 0, 0]), ("rotation", [0, 0, 0, 1]))] for n in nodes]
    for c in clip["channels"]:
        kind = {"translation": 0, "rotation": 1}.get(c["target"]["path"])
        if kind is None: continue
        s = clip["samplers"][c["sampler"]]
        when, what = numbers(s["input"])[:, 0], numbers(s["output"]).copy()
        if s.get("interpolation") == "CUBICSPLINE": what = what[1::3]
        if kind == 1:
            for i in range(1, len(what)):
                if what[i] @ what[i - 1] < 0: what[i] *= -1
        now = np.stack([np.interp(at, when, what[:, k]) for k in range(what.shape[1])], -1)
        local[c["target"]["node"]][kind] = now / np.linalg.norm(now, axis=-1, keepdims=True) if kind else now

    def world(i):
        p, r = local[i][0], turn(local[i][1])
        if i not in above: return p, r
        pp, pr = world(above[i])
        return pp + np.einsum("nij,nj->ni", pr, p), pr @ r

    right, left = next(h for h in HANDS if h[0] in named)
    (rp, rr), (lp, lr) = world(named[right]), world(named[left])
    turned, other = rr @ rr[0].T, lr @ lr[0].T
    game = lambda r: ABOUT @ r @ ABOUT
    return long, np.concatenate([(rp - rp[0]) @ ABOUT, back(game(turned)),
                                 np.einsum("nji,nj->ni", turned, lp - rp) @ ABOUT, back(game(np.swapaxes(turned, 1, 2) @ other))], -1)


with open(sys.argv[1], "wb") as out:
    out.write(struct.pack("<i", len(sys.argv) - 2))
    for made in sys.argv[2:]:
        called, source = made.split("=", 1)
        path, clip = source.rsplit(":", 1)
        long, rows = hands(path, clip)
        out.write(struct.pack("<B", len(called)) + called.encode() + struct.pack("<if", len(rows), long) + rows.astype("<f4").tobytes())
        print(called, len(rows), "moments,", round(long, 2), "s")
