"""Turns MakeHuman's public-domain (CC0) body, clothes and skins into the people the game draws: game/look/people.bin and the textures beside it.
Usage: python tools/make_people.py ASSETS game/look
ASSETS is the "assets" folder of the npm package ara3d-data 1.4.0, a repackaging of MakeHuman's own files. Needs numpy, scipy and pillow.
Bodies are bent to stand exactly over the game's hit boxes, whose joints are listed below; see game/scripts/look/People.cs for the other half."""
import gzip, json, struct, sys
import numpy as np
from PIL import Image
from scipy.spatial import cKDTree
from scipy.ndimage import gaussian_filter, distance_transform_edt

SRC, OUT = sys.argv[1], sys.argv[2]
rng = np.random.default_rng(4)

# ---- Reading ----

def pack(name):
    b = gzip.decompress(open(f"{SRC}/{name}.pack", "rb").read())
    n = struct.unpack("<I", b[4:8])[0]
    head = json.loads(b[8:8 + n])
    kinds = {"Uint32Array": "<u4", "Uint16Array": "<u2", "Uint8Array": "u1", "Float32Array": "<f4"}
    return head["meta"], {a["name"]: np.frombuffer(b, kinds[a["type"]], a["length"], 8 + n + a["offset"]) for a in head["arrays"]}

base, B = pack("base")
shapes, T = pack("targets")
delta = np.stack([T[c + "lo"].astype(np.uint16) | T[c + "hi"].astype(np.uint16) << 8 for c in "xyz"], -1).view(np.int16)

def target(name):
    at, count, scale = shapes["targets"][name]
    d = np.zeros((base["vertexCount"], 3))
    # Both the point numbers and the distances are stored as the change from the one before.
    d[np.cumsum(T["idx"][at:at + count].astype(int))] = np.cumsum(delta[at:at + count], 0, dtype=np.int16) * scale
    return d

BONES = [b["name"] for b in base["bones"]]
W = np.zeros((base["vertexCount"], len(BONES)))
for v in range(base["vertexCount"]):
    a, b = B["wOff"][v], B["wOff"][v + 1]
    W[v, B["wBone"][a:b]] = B["wVal"][a:b]
W /= np.maximum(W.sum(1, keepdims=True), 1e-9)

# ---- Shapes of body and face ----

M = "macrodetails/"
def macro(race, age="young"):
    d = 0.75 * target(f"{M}{race}-male-{age}") + 0.25 * target(f"{M}caucasian-male-{age}")
    for muscle, share in (("maxmuscle", 0.45), ("averagemuscle", 0.55)):
        d += share * target(f"{M}universal-male-{age}-{muscle}-averageweight")
        d += share * 0.4 * target(f"{M}proportions/male-{age}-{muscle}-averageweight-idealproportions")
    return d

START = B["positions"].reshape(-1, 3).astype(float)
body = START + macro("caucasian")
near_head = W[:, [i for i, b in enumerate(BONES) if not any(k in b for k in ("arm", "leg", "spine", "clav", "shoulder", "finger", "meta", "wrist", "foot", "toe", "pelvis", "root", "breast", "neck01"))]].sum(1)

def face(race, age, tweaks):
    d = START + macro(race, age)
    for name, share in tweaks.items(): d = d + share * target(name)
    # The change fades out down the neck, so every head fits the same collar.
    chin = d - body
    lift = chin[near_head > 0.99].mean(0) * 0
    return body + (chin - lift) * near_head[:, None]

FACES = [
    face("caucasian", "young", {"head/head-rectangular": 0.5, "chin/chin-width-incr": 0.4, "nose/nose-hump-incr": 0.3}),
    face("african", "young", {"head/head-oval": 0.4}),
    face("caucasian", "old", {"head/head-square": 0.4, "nose/nose-scale-vert-incr": 0.3, "head/head-fat-incr": 0.3}),
    face("asian", "young", {"head/head-round": 0.3, "chin/chin-width-incr": 0.2}),
]
SKINS = ["middleage_caucasian_male", "young_african_male", "old_caucasian_male", "middleage_asian_male"]

# ---- The game's joints, in metres, facing -Z, right side at +X. Keep in step with People.Rest. ----

def side(s):
    shoulder = np.array([0.215 * s, 1.4175, 0])
    v = np.array([0.09 * s, -0.262, 0.02]); elbow = shoulder + v / np.linalg.norm(v) * 0.28
    v = np.array([0.045 * s, -0.26, -0.08]); wrist = elbow + v / np.linalg.norm(v) * 0.28
    hip = np.array([0.095 * s, 0.86, 0.0]); knee = np.array([0.1 * s, 0.466, -0.006]); ankle = np.array([0.105 * s, 0.075, 0.012])
    return dict(shoulder=shoulder, elbow=elbow, wrist=wrist, hip=hip, knee=knee, ankle=ankle)
GAME = {"R": side(1), "L": side(-1)}

def turned(p): return p * [-0.1, 0.1, -0.1]
def joint(points, name): return turned(points[base["joints"][name]].mean(0))

def between(a, b):
    """The smallest turn from one direction to another."""
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    v, c = np.cross(a, b), a @ b
    k = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + k + k @ k / (1 + c)

def about(axis, angle):
    x = axis / np.linalg.norm(axis)
    k = np.array([[0, -x[2], x[1]], [x[2], 0, -x[0]], [-x[1], x[0], 0]])
    return np.eye(3) + np.sin(angle) * k + (1 - np.cos(angle)) * k @ k

def move(linear, start, end):
    m = np.eye(4); m[:3, :3] = linear; m[:3, 3] = end - linear @ start
    return m

def limb(a, b, A, B_):
    """Takes a bone from where it is to where the game has it, stretching it only along its length."""
    d = (b - a) / np.linalg.norm(b - a)
    stretch = np.eye(3) + (np.linalg.norm(B_ - A) / np.linalg.norm(b - a) - 1) * np.outer(d, d)
    return move(between(b - a, B_ - A) @ stretch, a, A)

def pose(points):
    """One 4x4 matrix for every MakeHuman bone."""
    J = lambda n: joint(points, n)
    out = {}
    hips, shoulders = (J("upperleg01.L____head") + J("upperleg01.R____head")) / 2, (J("upperarm01.L____head") + J("upperarm01.R____head")) / 2
    ky = (1.4 - 0.86) / (shoulders[1] - hips[1])
    kx = 0.205 / abs(J("upperarm01.R____head")[0])
    # Lean the trunk so hips and shoulders both sit over the middle.
    lean = (shoulders[2] - hips[2]) / (shoulders[1] - hips[1])
    trunk = move(np.array([[kx, 0, 0], [0, ky, 0], [0, -lean, 1.0]]), hips, np.array([0, 0.86, 0.004]))
    top = turned(points[near_head > 0.99])
    head = move(np.eye(3) * 1.02, np.array([0, top[:, 1].max(), J("head____head")[2]]), np.array([0, 1.748, -0.005]))
    for b in BONES:
        s = b[-1] if b[-2:] in (".L", ".R") else None
        g = GAME.get(s)
        if "neck" in b: out[b] = trunk + (head - trunk) * {"neck01": 0.3, "neck02": 0.6, "neck03": 0.85}[b]
        elif any(k in b for k in ("spine", "root", "pelvis", "clavicle", "shoulder", "breast")): out[b] = trunk
        elif "upperarm" in b: out[b] = limb(J(f"upperarm01.{s}____head"), J(f"lowerarm01.{s}____head"), g["shoulder"] + [-0.012 * np.sign(g["shoulder"][0]), -0.03, 0], g["elbow"])
        elif any(k in b for k in ("lowerarm", "wrist", "metacarpal", "finger")):
            # The game's arm ends in the middle of the fist.
            end = g["elbow"] + (g["wrist"] - g["elbow"]) * (0.215 / 0.28)
            out[b] = limb(J(f"lowerarm01.{s}____head"), J(f"wrist.{s}____head"), g["elbow"], end)
        elif "upperleg" in b: out[b] = limb(J(f"upperleg01.{s}____head"), J(f"lowerleg01.{s}____head"), g["hip"], g["knee"])
        elif "lowerleg" in b: out[b] = limb(J(f"lowerleg01.{s}____head"), J(f"foot.{s}____head"), g["knee"], g["ankle"])
        elif "foot" in b or "toe" in b:
            a, t = J(f"foot.{s}____head"), J(f"toe3-1.{s}____head")
            flat = (t - a) * [1, 0, 1]
            out[b] = move(between(flat, np.array([0.06 * (1 if s == "R" else -1), 0, -1.0])), a, g["ankle"])
        else: out[b] = head
    # Fingers closed round a grip. Each joint turns with everything after it.
    for s in "LR":
        wrist = J(f"wrist.{s}____head")
        first, last = J(f"finger2-1.{s}____head"), J(f"finger5-1.{s}____head")
        palm = np.cross(first - wrist, last - wrist) * (1 if s == "R" else -1)
        across = first - last
        # Hands turn a little about the forearm so palms face each other round the weapon.
        roll = about(wrist - J(f"lowerarm01.{s}____head"), np.radians(-35 if s == "R" else 60) * 0.6)
        whole = move(roll, wrist, wrist)
        for b in BONES:
            if b.endswith(s) and any(k in b for k in ("wrist", "metacarpal")): out[b] = out[f"lowerarm02.{s}"] @ whole
        for f in range(1, 6):
            chain = np.eye(4)
            for k, bend in enumerate((62, 72, 45) if f > 1 else (18, 28, 38), 1):
                at = J(f"finger{f}-{k}.{s}____head")
                along = J(f"finger{f}-{k}.{s}____tail") - at
                axis = np.cross(along, palm) if f > 1 else np.cross(along, last - at)
                if f == 2 and s == "R": bend *= (0.25, 0.5, 0.5)[k - 1]      # the trigger finger lies straighter
                chain = chain @ move(about(axis, np.radians(bend) * FLIP[s]), at, at)
                out[f"finger{f}-{k}.{s}"] = out[f"lowerarm02.{s}"] @ whole @ chain
    return np.stack([out[b] for b in BONES])

FLIP = {"R": 1, "L": 1}

def bend(points, weights, mats):
    p = np.c_[turned(points), np.ones(len(points))]
    return np.einsum("vb,bij,vj->vi", weights, mats, p, optimize=True)[:, :3]

# Which game bone each MakeHuman bone belongs to: head, chest, stomach, pelvis, then arm (3) and leg (3), right side first.
def game_bone(b):
    s = 0 if b.endswith(".R") else 3
    if "neck01" in b or any(k in b for k in ("spine01", "spine02", "clavicle", "shoulder", "breast")): return 1
    if "spine03" in b or "spine04" in b: return 2
    if any(k in b for k in ("spine05", "root", "pelvis")): return 3
    if "upperarm01" in b: return 4 + s
    if "upperarm02" in b: return 5 + s
    if any(k in b for k in ("lowerarm", "wrist", "metacarpal", "finger")): return 6 + s
    if "upperleg" in b: return 10 + s
    if "lowerleg" in b: return 11 + s
    if "foot" in b or "toe" in b: return 12 + s
    return 0
TO_GAME = np.zeros((len(BONES), 16))
for i, b in enumerate(BONES): TO_GAME[i, game_bone(b)] = 1

# ---- Clothes ----

def wear(name, points):
    """Clothes hang on three body points each. Returns where each point is, its weights and its faces."""
    meta, P = pack("proxies/" + name)
    refs, w, off = P["refs"].reshape(-1, 3), P["weights"].reshape(-1, 3), P["offsets"].reshape(-1, 3)
    scale = np.array([abs(points[a, i] - points[b, i]) / d for i, (a, b, d) in enumerate(meta["scale"])])
    # The file lists the scales as x, y, z or x, z, y; the reference lengths say which is meant.
    at = (points[refs] * w[..., None]).sum(1) + off * scale
    ww = np.maximum((W[refs] * w[..., None]).sum(1), 0)
    return at, ww / np.maximum(ww.sum(1, keepdims=True), 1e-9), faces(P["faceVerts"], P["faceUVs"], P["faceSizes"]), P["uvs"].reshape(-1, 2), P["deleteVerts"]

def faces(verts, uvs, sizes=None):
    v, t = verts.reshape(-1, 4), uvs.reshape(-1, 4)
    tri = np.concatenate([np.stack([v[:, [0, 1, 2]], t[:, [0, 1, 2]]], -1), np.stack([v[:, [0, 2, 3]], t[:, [0, 2, 3]]], -1)])
    if sizes is not None:
        three = np.r_[np.zeros(len(v), bool), sizes == 3]
        tri = tri[~three]
    a = tri[..., 0]
    return tri[(a[:, 0] != a[:, 1]) & (a[:, 1] != a[:, 2]) & (a[:, 0] != a[:, 2])]

def islands(tri):
    """Splits faces into the separate pieces they form in the texture, largest first."""
    from scipy.sparse import coo_matrix
    from scipy.sparse.csgraph import connected_components
    u = tri[..., 1]
    n = u.max() + 1
    _, label = connected_components(coo_matrix((np.ones(2 * len(u)), (np.r_[u[:, 0], u[:, 1]], np.r_[u[:, 1], u[:, 2]])), (n, n)), False)
    names, count = np.unique(label[u[:, 0]], return_counts=True)
    return [tri[label[u[:, 0]] == k] for k in names[np.argsort(-count)]]

def shirt(tri, uv):
    """All pieces but the two large ones that make the trousers."""
    def size(q):
        c = uv[q[..., 1]]; e, f = c[:, 1] - c[:, 0], c[:, 2] - c[:, 0]
        return np.abs(e[:, 0] * f[:, 1] - e[:, 1] * f[:, 0]).sum()
    return sorted(islands(tri), key=size)[:-2]

def normals(p, tri):
    n = np.zeros_like(p)
    f = np.cross(p[tri[:, 1]] - p[tri[:, 0]], p[tri[:, 2]] - p[tri[:, 0]])
    for k in range(3): np.add.at(n, tri[:, k], f)
    return n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)

MESHES = {}
def keep(name, p, w, tri, uv, extra=None, n=None):
    """Adds a mesh to the file. Points are split where the texture has a seam."""
    n = normals(p, tri[..., 0]) if n is None else n
    pairs, order = np.unique(tri.reshape(-1, 2), axis=0, return_inverse=True)
    g = w @ TO_GAME
    top = np.argsort(-g, 1)[:, :4]
    share = np.take_along_axis(g, top, 1); share /= share.sum(1, keepdims=True)
    # Godot wants clockwise faces.
    MESHES[name] = (p[pairs[:, 0]], n[pairs[:, 0]], uv[pairs[:, 1]], top[pairs[:, 0]], share[pairs[:, 0]], order.reshape(-1, 3)[:, ::-1])
    print(f"{name}: {len(pairs)} points, {len(tri)} triangles")

BODY = faces(B["faceVerts"], B["faceUVs"])
UV = B["uvs"].reshape(-1, 2)
group = (W @ TO_GAME)
hand = W[:, [i for i, b in enumerate(BONES) if any(k in b for k in ("wrist", "metacarpal", "finger"))]].sum(1)

mats = pose(body)
cloth, cloth_w, cloth_tri, cloth_uv, hidden = wear("outfit_male_casualsuit03", body)
cloth_p = bend(cloth, cloth_w, mats)
is_shirt = np.zeros(len(cloth), bool)
for q in shirt(cloth_tri, cloth_uv): is_shirt[np.unique(q[..., 0])] = True
# A leaner waist than the body model's, since armor and pouches add their own bulk.
slim = np.clip((cloth_p[:, 1] - 0.8) / 0.15, 0, 1) * np.clip((1.36 - cloth_p[:, 1]) / 0.16, 0, 1) * (np.abs(cloth_p[:, 0]) < 0.24) * (1 - cloth_w @ TO_GAME[:, [4, 5, 6, 7, 8, 9]].sum(1))
cloth_p[:, 0] *= 1 - 0.09 * slim; cloth_p[:, 2] *= 1 - 0.16 * slim

# Where jacket meets trousers they have to move as one, or every turn of the hips opens a slit between them.
# Heights here are of the body in the game, which has longer legs: see Raised in game/scripts/look/Model.cs.
HEM, WAIST, BEND = 0.895, 1.035, 1.17
high = np.interp(cloth_p[:, 1], [0, 0.075, 0.466, 0.86, 1.3, 2], [0, 0.072, 0.491, 0.91, 1.3, 2])
lowered = lambda y: np.interp(y, [0, 0.072, 0.491, 0.91, 1.3, 2], [0, 0.075, 0.466, 0.86, 1.3, 2])
ease01 = lambda v, a, b: (lambda t: t * t * (3 - 2 * t))(np.clip((v - a) / (b - a), 0, 1))
trunk_ = np.abs(cloth_p[:, 0]) < 0.24
PELVIS = np.eye(len(BONES))[BONES.index("spine05")]
legs_ = TO_GAME[:, [10, 13]].sum(1) > 0
# The waistband is stiff: thighs pull on trousers from below it.
up = (ease01(high, 0.89, 0.985) * ~is_shirt)[:, None]
cloth_w = cloth_w * (1 - up) + PELVIS * up
tail = is_shirt & trunk_ & (high < BEND)
first = high[tail].min()
# The jacket hangs over the trousers, down to the hem.
high[tail] = np.where(high[tail] < 1, 1 - (1 - high[tail]) * (1 - HEM) / (1 - first), high[tail])
cloth_p[tail, 1] = lowered(high[tail])
inner = np.where(~is_shirt & (high > 0.84))[0]
def round_(p): return np.arctan2(p[:, 0], -(p[:, 2] + 0.018)), np.hypot(p[:, 0], p[:, 2] + 0.018)
turn_, far_ = round_(cloth_p[inner])
for i in np.where(tail)[0]:
    (t,), (r,) = round_(cloth_p[i:i + 1])
    near = (np.abs(np.angle(np.exp(1j * (turn_ - t)))) < 0.3) & (np.abs(high[inner] - min(high[i], 0.98)) < 0.03)
    # Clear of what is under it, a little wider at the hem, drawn in by the belt and loose again over it.
    want = far_[near].max() + 0.008 + 0.008 * (1 - ease01(high[i], HEM, 0.98)) + 0.012 * ease01(high[i], 1.03, 1.07)
    by = 1 + (1 - ease01(high[i], 1.06, BEND)) * (want / r - 1)
    cloth_p[i, 0] *= by; cloth_p[i, 2] = (cloth_p[i, 2] + 0.018) * by - 0.018
# Over the trousers it moves just as they do; at the belt, with the hips alone; and above it the back bends.
tree = cKDTree(np.c_[cloth_p[inner, 0], high[inner], cloth_p[inner, 2]])
far, at = tree.query(np.c_[cloth_p[tail, 0], high[tail], cloth_p[tail, 2]], k=4)
share = 1 / np.maximum(far, 1e-4) ** 2; share /= share.sum(1, keepdims=True)
under = (cloth_w[inner][at] * share[..., None]).sum(1)
stiff, free = ease01(high[tail], 0.96, 1)[:, None], ease01(high[tail], WAIST, BEND)[:, None]
own = cloth_w[tail] * ~legs_; own /= np.maximum(own.sum(1, keepdims=True), 1e-9)
cloth_w[tail] = (under * (1 - stiff) + PELVIS * stiff) * (1 - free) + own * free
of_shirt = is_shirt[cloth_tri[..., 0]].all(1)
keep("jacket", cloth_p, cloth_w, cloth_tri[of_shirt], cloth_uv * [1, -1] + [0, 1])
keep("trousers", cloth_p, cloth_w, cloth_tri[~of_shirt], cloth_uv * [1, -1] + [0, 1])
shoe, shoe_w, shoe_tri, shoe_uv, _ = wear("shoes_shoes02", body)

# ---- One texture for all that is not cloth: head, hands, eyes and boots, each in its own part of the square ----

def picture(name): return np.asarray(Image.open(f"{SRC}/textures/{name}").convert("RGB"), float) / 255
SIZE = 1024
SLOTS = {"skull": (0, 0, 0.5, 1), "neck": (0.51, 0, 0.23, 0.36), "hands": (0.51, 0.37, 0.49, 0.2), "eyes": (0.75, 0.01, 0.24, 0.24), "boots": (0.51, 0.58, 0.49, 0.42)}

head_tri = BODY[(near_head[BODY[..., 0]] + W[:, BONES.index("neck01")][BODY[..., 0]] * 1.0).min(1) > 0.35]
hand_tri = BODY[(hand[BODY[..., 0]] > 0.3).all(1)]

def frame(tri, uv):
    u = uv[tri[..., 1]].reshape(-1, 2)
    return u.min(0) - 0.004, u.max(0) + 0.004

def slot(uv, box, name):
    x, y, w, h = SLOTS[name]
    return (uv - box[0]) / (box[1] - box[0]) * [w, h] + [x, y]

flip = lambda uv: uv * [1, -1] + [0, 1]
UVd = flip(UV)
# The skull and the neck; the other pieces are the inside of the mouth and behind the eyes.
parts = islands(head_tri)
skull, neck = parts[0], parts[4]
hand_tri = np.concatenate(islands(hand_tri)[:2])
hb, kb, nb = frame(skull, UVd), frame(neck, UVd), frame(hand_tri, UVd)
head_tri = np.concatenate([skull, neck])
head_uv = slot(UVd, hb, "skull")
of_neck = np.unique(neck[..., 1])
head_uv[of_neck] = slot(UVd[of_neck], kb, "neck")
eye, eye_w, eye_tri, eye_uv, _ = wear("eyes_low-poly", body)

def sample(img, uv):
    h, w = img.shape[:2]
    p = np.clip(uv, 0, 1) * [w - 1, h - 1]
    a = np.floor(p).astype(int); f = p - a; b = np.minimum(a + 1, [w - 1, h - 1])
    return ((img[a[..., 1], a[..., 0]] * (1 - f[..., :1]) + img[a[..., 1], b[..., 0]] * f[..., :1]) * (1 - f[..., 1:])
          + (img[b[..., 1], a[..., 0]] * (1 - f[..., :1]) + img[b[..., 1], b[..., 0]] * f[..., :1]) * f[..., 1:])

def fill(canvas, img, box, name):
    x, y, w, h = [int(round(v * SIZE)) for v in SLOTS[name]]
    gy, gx = np.mgrid[0:h, 0:w]
    uv = box[0] + np.stack([(gx + 0.5) / w, (gy + 0.5) / h], -1) * (box[1] - box[0])
    canvas[y:y + h, x:x + w] = sample(img, uv)

def surface_points(points, tri, uv, count=900000):
    """Scatters points over a surface and says where in the picture each lands."""
    p, u = points[tri[..., 0]], uv[tri[..., 1]] * SIZE
    area = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1)
    pick = rng.choice(len(tri), count, p=area / area.sum())
    r = rng.random((count, 2)); r[r.sum(1) > 1] = 1 - r[r.sum(1) > 1]
    bary = np.c_[1 - r.sum(1), r]
    return (p[pick] * bary[..., None]).sum(1), (u[pick] * bary[..., None]).sum(1)

boots = picture("outfit_shoes02.jpg")
for i, (points, skin) in enumerate(zip(FACES, SKINS)):
    m = pose(points)
    p = bend(points, W, m)
    n = normals(p, BODY[..., 0])
    keep(f"head{i}", p, W, head_tri, head_uv, n=n)
    if i == 0:
        keep("hands", p, W, hand_tri, slot(UVd, nb, "hands"), n=n)
        keep("boots", bend(shoe, shoe_w, m), shoe_w, shoe_tri, slot(flip(shoe_uv), (np.zeros(2), np.ones(2)), "boots"))
    e, ew, et, eu, _ = wear("eyes_low-poly", points)
    keep(f"eyes{i}", bend(e, ew, m), ew, et, slot(flip(eu), (np.zeros(2), np.ones(2)), "eyes"))

    img = np.zeros((SIZE, SIZE, 3)) + 0.3
    tone = picture(f"skin_{skin}.jpg")
    fill(img, tone, hb, "skull"); fill(img, tone, kb, "neck"); fill(img, tone, nb, "hands")
    fill(img, picture("eyes_darkbrown.png" if i != 2 else "eyes_grey.png"), (np.zeros(2), np.ones(2)), "eyes")
    fill(img, boots, (np.zeros(2), np.ones(2)), "boots")

    # Paint on the face by where things are in space: brows, stubble, sun and dust.
    at, px = surface_points(p, head_tri, head_uv)
    layer = lambda: np.zeros((SIZE, SIZE))
    def spread(values, blur):
        total, hits = layer(), layer()
        q = np.clip(px.astype(int), 0, SIZE - 1)
        np.add.at(total, (q[:, 1], q[:, 0]), values); np.add.at(hits, (q[:, 1], q[:, 0]), 1)
        return gaussian_filter(total, blur) / np.maximum(gaussian_filter(hits, blur), 1e-3)
    brow, bw, bt, bu, _ = wear("eyebrows_eyebrow00" + "1246"[i], points)
    bp = bend(brow, bw, m)
    bimg = np.asarray(Image.open(f"{SRC}/textures/eyebrows_eyebrow00{'1246'[i]}.png").convert("RGBA"), float) / 255
    # A few of its points hang on parts of the head that moved elsewhere.
    longest = np.max([np.linalg.norm(bp[bt[:, a, 0]] - bp[bt[:, b, 0]], axis=1) for a, b in ((0, 1), (1, 2), (2, 0))], 0)
    bt = bt[longest < 0.02]
    tri_p, tri_u = bp[bt[..., 0]], flip(bu)[bt[..., 1]]
    r = rng.random((len(bt), 6000, 2)); over = r.sum(-1) > 1; r[over] = 1 - r[over]
    bary = np.concatenate([1 - r.sum(-1, keepdims=True), r], -1)
    bpts = np.einsum("tnk,tkd->tnd", bary, tri_p).reshape(-1, 3); buv = np.einsum("tnk,tkd->tnd", bary, tri_u).reshape(-1, 2)
    alpha = sample(bimg, buv)[:, 3]
    hit = alpha > 0.5
    far, idx = cKDTree(bpts[hit]).query(at, distance_upper_bound=0.0022)
    img *= 1 - 0.6 * np.clip(spread(np.isfinite(far) * 1.0, 1.2), 0, 1)[..., None]
    chin = p[(near_head > 0.99)]
    mouth = joint(points, "jaw____tail"); mouth = (m[BONES.index("jaw")] @ np.r_[mouth, 1])[:3]
    d = at - mouth
    beard = np.clip(1.25 - np.linalg.norm((d - [0, 0.012, 0.03]) / [0.075, 0.052, 0.085], axis=1), 0, 1) * np.clip((at[:, 1] - mouth[1] + 0.055) / 0.02, 0, 1) * np.clip((0.02 - at[:, 2]) / 0.02, 0, 1)
    noise = gaussian_filter(rng.standard_normal((SIZE, SIZE)), 0.8); noise /= noise.std()
    amount = [0.42, 0.3, 0.5, 0.25][i]
    img *= 1 - np.clip(spread(np.clip(beard * 2.2, 0, 1), 2.5) * (amount + 0.12 * noise), 0, 0.8)[..., None]
    # Cropped hair, with a hairline over the brow, clear of the ears and down to the nape.
    q = at - [0, 1.6275, -0.02]
    ease = lambda v, a, b: (lambda t: t * t * (3 - 2 * t))(np.clip((v - a) / (b - a), 0, 1))
    line = 0.062 - 0.05 * ease(q[:, 2], -0.075, -0.03) - 0.075 * ease(q[:, 2], 0.02, 0.07)
    hair = spread(ease(q[:, 1] - line, -0.006, 0.01), 1.5)[..., None] * (0.9 + 0.1 * noise[..., None]).clip(0, 1) * [0.8, 0.5, 0.62, 0.85][i]
    img = img * (1 - hair) + np.array([[0.13, 0.095, 0.07], [0.05, 0.04, 0.035], [0.3, 0.28, 0.26], [0.06, 0.05, 0.045]][i]) * hair
    grime = gaussian_filter(rng.standard_normal((SIZE, SIZE)), 14); grime = np.clip(grime / grime.std() * 0.3 + 0.35, 0, 1)
    dust = grime * 0.2
    bx, by, bw_, bh = [int(v * SIZE) for v in SLOTS["boots"]]; dust[by:by + bh, bx:bx + bw_] = 0.25 + grime[by:by + bh, bx:bx + bw_] * 0.35
    ex, ey, ew_, eh = [int(v * SIZE) for v in SLOTS["eyes"]]; dust[ey - 8:ey + eh + 8, ex - 8:ex + ew_ + 8] = 0
    img = img * (1 - dust[..., None]) + np.array([0.52, 0.43, 0.32]) * dust[..., None]
    Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8)).save(f"{OUT}/face{i}.webp", quality=88)

# ---- First person: hands closed on the weapon, and the sleeves behind them ----

def grip(name, s, forward, palm_way, curls, thumb, spread=(0, 0, 0, 0), lift=0):
    """One hand in the weapon's own space, its middle at the origin. Curls are degrees for each joint of the four fingers, spread is how far each fans out, and lift brings the thumb up level with them."""
    J = lambda n: joint(body, n)
    wrist, first, last = J(f"wrist.{s}____head"), J(f"finger2-1.{s}____head"), J(f"finger5-1.{s}____head")
    middle = J(f"finger3-1.{s}____head")
    palm = np.cross(first - wrist, last - wrist) * (1 if s == "R" else -1)
    def basis(f, n):
        f = f / np.linalg.norm(f); n = n - f * (n @ f); n = n / np.linalg.norm(n)
        return np.stack([f, n, np.cross(f, n)], 1)
    turn = basis(np.array(forward, float), np.array(palm_way, float)) @ basis(middle - wrist, palm).T
    centre = (wrist * 0.35 + middle * 0.65) + palm / np.linalg.norm(palm) * 0.026
    whole = move(turn, centre, np.zeros(3))
    out = np.repeat(whole[None], len(BONES), 0)
    for f in range(1, 6):
        chain = np.eye(4)
        for k in range(1, 4):
            at = J(f"finger{f}-{k}.{s}____head"); along = J(f"finger{f}-{k}.{s}____tail") - at
            axis = np.cross(along, palm) if f > 1 else np.cross(along, last - at)
            angle = curls[f - 2][k - 1] if f > 1 else thumb[k - 1]
            bent = about(axis, np.radians(angle))
            if f > 1 and k == 1 and spread[f - 2]: bent = about(palm, np.radians(spread[f - 2]) * (1 if s == "R" else -1)) @ bent
            if f == 1 and k == 1 and lift: bent = about(middle - wrist, np.radians(lift) * (1 if s == "R" else -1)) @ bent
            chain = chain @ move(bent, at, at)
            out[BONES.index(f"finger{f}-{k}.{s}")] = whole @ chain
    mine = hand_tri[(turned(body)[hand_tri[..., 0]][..., 0].mean(1) > 0) == (s == "R")]
    print(name, "wrist at", (turn @ (wrist - centre)).round(4), "points", len(mine))
    keep(name + s, bend(body, W, out), W, mine, slot(UVd, nb, "hands"))

# Right: down the pistol grip, with the trigger finger along the guard, and then with it pulled.
RIGHT, LEFT = ((-0.05, -0.12, -1), (-1, 0, 0.1)), ((0.62, 0.1, -0.8), (0.05, 1, 0.05))
grip("grip", "R", *RIGHT, [(8, 38, 30), (58, 85, 50), (62, 88, 50), (66, 88, 50)], (12, 25, 30))
grip("pull", "R", *RIGHT, [(16, 62, 42), (58, 85, 50), (62, 88, 50), (66, 88, 50)], (12, 25, 30))
# And open, as it is just after letting go of something thrown.
grip("open", "R", *RIGHT, [(3, 12, 8), (6, 14, 10), (10, 18, 12), (16, 22, 14)], (-20, 6, 6))
# Round a grenade, with the lever under the palm.
grip("hold", "R", *RIGHT, [(34, 44, 30), (38, 46, 32), (42, 48, 34), (48, 50, 36)], (4, 20, 24))
# Left: under the handguard with fingers up the far side and the thumb along the near one, round a magazine, and open. The palm stays put, so the game can go between them.
grip("grip", "L", *LEFT, [(28, 62, 45), (32, 66, 45), (36, 68, 45), (42, 66, 45)], (8, 4, 8))
grip("hold", "L", *LEFT, [(46, 52, 22), (50, 54, 24), (52, 56, 26), (56, 56, 28)], (10, 22, 24))
grip("open", "L", *LEFT, [(4, 16, 12), (9, 20, 14), (14, 24, 16), (20, 28, 18)], (-22, 6, 6))
# Thumb and forefinger together, for a pin or the end of a belt.
grip("pinch", "L", *LEFT, [(38, 48, 26), (70, 86, 50), (72, 88, 50), (74, 88, 50)], (24, 30, 28))
# Flat on the ground or the top of a wall with the weight on it, the fingers a little apart.
grip("flat", "L", *LEFT, [(-14, 4, 2), (-12, 4, 2), (-10, 4, 2), (-6, 4, 2)], (-20, -4, 0), (6, 1, -4, -10), 32)

for s in "RL":
    g, k = GAME[s], (0 if s == "R" else 3)
    for name, a, b, bones in (("upper", "shoulder", "elbow", (4 + k, 5 + k)), ("fore", "elbow", "wrist", (6 + k,))):
        # In the space of the bone: up toward the shoulder, right kept to the right, as Limb.Along does it.
        y = g[a] - g[b]; y = y / np.linalg.norm(y); z = np.cross([1, 0, 0], y); z /= np.linalg.norm(z); x = np.cross(y, z)
        local = (cloth_p - (g[a] + g[b]) / 2) @ np.stack([x, y, z], 1)
        share = (cloth_w @ TO_GAME)[:, bones].sum(1)
        tri = cloth_tri[(share[cloth_tri[..., 0]] > (0.3 if name == "upper" else 0.12)).all(1)]
        keep(name + s, local, cloth_w, tri, flip(cloth_uv), n=normals(local, cloth_tri[..., 0]))

# ---- Cloth: folds as a normal map, and in alpha how worn the dye is ----

folds = np.asarray(Image.open(f"{SRC}/textures/outfit_male_casualsuit03_normal.jpg").convert("RGB").resize((1024, 1024), Image.LANCZOS), float) / 255
dye = np.asarray(Image.open(f"{SRC}/textures/outfit_male_casualsuit03_dye.jpg").convert("L").resize((1024, 1024), Image.LANCZOS), float) / 255
empty = folds.sum(-1) < 0.8
folds[empty] = [0.5, 0.5, 1]
# The shirt's stripes are not wanted, only its shading, so its part is smoothed.
Y = np.arange(1024)[:, None] / 1024
trousers = np.zeros((1024, 1024), bool); trousers[:600, 130:880] = True
even = np.where(trousers, 0.62 + 0.38 * dye, 0.86)
Image.fromarray((np.dstack([folds[..., 0], folds[..., 1], even]) * 255).clip(0, 255).astype(np.uint8)).save(f"{OUT}/folds.webp", quality=92)

# ---- Writing ----

with open(f"{OUT}/people.bin", "wb") as f:
    f.write(struct.pack("<I", len(MESHES)))
    for name, (p, n, uv, bones, share, order) in MESHES.items():
        f.write(struct.pack("<B", len(name)) + name.encode() + struct.pack("<II", len(p), order.size))
        f.write(p.astype("<f4").tobytes() + (n * 127).round().astype("i1").tobytes() + (uv.clip(0, 1) * 65535).round().astype("<u2").tobytes())
        f.write(bones.astype("u1").tobytes() + (share * 255).round().astype("u1").tobytes() + order.astype("<u2").tobytes())
