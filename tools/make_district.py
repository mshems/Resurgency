"""Lays out the district: one large map with a lower town, a dry canal, and an upper town behind a retaining wall.
Usage: python3 tools/make_district.py game/config/maps/district.json
Everything solid is a box, because the server, its bots and the players all build the same world from the list. "look" says what the game
draws for a box, and "props" are things nobody can bump into. x is east, y is up, negative z is north. Players start in the south."""
import json, math, random, sys

R = random.Random(7)
BOXES, PROPS, ROOMS = [], [], []
UP = 3.6                      # height of the upper town
FLOOR = 3.2                   # storey height
RISER = FLOOR / 18            # low enough that bots and people walk up without jumping
BED = -2.6                    # bottom of the canal
MAT = {"concrete": "material.concrete", "plaster": "material.plaster", "wood": "material.wood", "sand": "material.sand", "steel": "material.steel"}

def n(v): return int(v) if v == int(v) else round(v, 3)

def box(x0, y0, z0, x1, y1, z1, look, mat="concrete", color=""):
    if x1 - x0 < 1e-4 or y1 - y0 < 1e-4 or z1 - z0 < 1e-4: return
    b = {"from": [n(x0), n(y0), n(z0)], "to": [n(x1), n(y1), n(z1)], "material": MAT[mat], "look": look}
    if color: b["color"] = color
    BOXES.append(b)

def prop(kind, x, y, z, turn=0, size=1, to=None, color=""):
    p = {"kind": kind, "at": [n(x), n(y), n(z)]}
    if to: p["to"] = [n(v) for v in to]
    if turn: p["turn"] = n(turn % 360)
    if size != 1: p["size"] = n(size)
    if color: p["color"] = color
    PROPS.append(p)

PAINTS = ["d9bd92", "cfae86", "e3d0ab", "c9a07c", "d8c7a8", "c4b294", "d3b9a0", "b9a98f", "dcc08a", "c8b8a2"]

# ---- Walls with openings ----

def wall(axis, at, a, b, y0, y1, thick, openings=(), look="wall", mat="plaster", color="", outward=1):
    """A wall along x (axis 'x', standing at z = at) or along z. Openings are (middle, width, bottom, top, kind), heights from y0."""
    def put(u0, u1, v0, v1, l=look):
        if axis == "x": box(u0, v0, at, u1, v1, at + thick, l, mat, color)
        else: box(at, v0, u0, at + thick, v1, u1, l, mat, color)
    u = a
    for mid, wide, low, high, kind in sorted(openings):
        left, right = mid - wide / 2, mid + wide / 2
        put(u, left, y0, y1)
        if low > 0: put(left, right, y0, y0 + low)
        put(left, right, y0 + high, y1)
        x, z = (mid, at + thick / 2) if axis == "x" else (at + thick / 2, mid)
        prop(kind, x, y0 + low, z, (0 if outward > 0 else 180) if axis == "x" else (90 if outward > 0 else 270), to=[wide, high - low, thick])
        u = right
    put(u, b, y0, y1)

WINDOW = (1.2, 1.0, 2.15, "window")
def windows(a, b, doors=(), every=3.0, kind=None, gap=0.0):
    """Evenly spaced windows between a and b, leaving out those that would touch a door."""
    wide = b - a; count = max(1, round((wide - 1) / every)); out = list(doors)
    for i in range(count):
        mid = a + (i + 0.5) * wide / count
        if any(abs(mid - d[0]) < d[1] / 2 + 1.0 for d in doors) or R.random() < gap: continue
        out.append((mid,) + (kind or WINDOW))
    return out

def door(mid, wide=1.4, high=2.25, kind="door"): return (mid, wide, 0, high, kind)
def shopfront(mid, wide=3.0): return (mid, wide, 0, 2.6, "shopfront")

def stairs(x, z, way, y, high=FLOOR, wide=1.5, tread=0.33, look="stairs", mat="concrete", base=None):
    """Solid steps starting at (x, z) and climbing toward way: +x, -x, +z or -z. The other axis runs from x or z to x or z + wide."""
    count = round(high / RISER); rise = high / count
    base = y if base is None else base
    for i in range(count):
        a, b = i * tread, (i + 1) * tread
        top = y + rise * (i + 1)
        if way == "+x": box(x + a, base, z, x + b, top, z + wide, look, mat)
        if way == "-x": box(x - b, base, z, x - a, top, z + wide, look, mat)
        if way == "+z": box(x, base, z + a, x + wide, top, z + b, look, mat)
        if way == "-z": box(x, base, z - b, x + wide, top, z - a, look, mat)
    return count * tread

def slab(x0, z0, x1, z1, top, thick=0.22, holes=(), look="slab", mat="concrete"):
    """A floor with rectangular holes in it (x0, z0, x1, z1)."""
    xs = sorted({x0, x1, *[min(max(v, x0), x1) for h in holes for v in (h[0], h[2])]})
    for a, b in zip(xs, xs[1:]):
        cut = sorted((max(h[1], z0), min(h[3], z1)) for h in holes if h[0] < b - 1e-6 and h[2] > a + 1e-6)
        z = z0
        for c, d in cut:
            box(a, top - thick, z, b, top, c, look, mat); z = max(z, d)
        box(a, top - thick, z, b, top, z1, look, mat)

def shell(x0, z0, x1, z1, y=0, floors=2, doors=None, color=None, roof=True, stair=(1.3, 0.0), inner=(), every=3.0, high=FLOOR, parapet=0.95, holes=(), kind="window", use="home", fronts=None):
    """A building people can go into, with stairs up to each floor and onto the roof. doors: {"n": [...], ...} openings on the ground floor."""
    color = color or R.choice(PAINTS); doors = doors or {}; t = 0.3
    top = y + floors * high
    # Every storey's stairs stand beside the last one's and go the other way, so each landing leads to the next flight.
    run = round(high / RISER) * 0.33; sx, sz = x0 + t + stair[0], z0 + t + stair[1]
    flights = floors if roof else floors - 1
    lanes = [(sx, sz + (i % 2) * 1.5, sx + run, sz + (i % 2) * 1.5 + 1.5) for i in range(flights)]
    for f in range(floors):
        b = y + f * high
        for side, axis, at, a, e, out in (("n", "x", z0, x0, x1, -1), ("s", "x", z1 - t, x0, x1, 1), ("w", "z", x0, z0 + t, z1 - t, -1), ("e", "z", x1 - t, z0 + t, z1 - t, 1)):
            fixed = list(doors.get(side, [])) if f == 0 else list((fronts or {}).get((side, f), []))
            ops = windows(a + (t if axis == "x" else 0), e - (t if axis == "x" else 0), fixed, every, gap=0.12 if f else 0.3)
            if any(d[3] - 0 >= 2.6 and d[4] == "shopfront" for d in fixed): ops = fixed
            # No window where a flight of stairs runs along the wall.
            if flights and side == "n" : ops = [o for o in ops if o in fixed or not (o[0] + .6 > sx and o[0] - .6 < sx + run)]
            if flights and side == "w": ops = [o for o in ops if o in fixed or not (o[0] + .6 > sz and o[0] - .6 < sz + 3)]
            wall(axis, at, a, e, b, b + high - 0.22, t, ops, color=color, outward=out)
        cut = [lanes[f]] if f < flights else []
        slab(x0, z0, x1, z1, b + high, holes=cut + [h[1:] for h in holes if h[0] == f], look="roof" if f == floors - 1 else "slab")
        if f < flights:
            lx, lz, hx, _ = lanes[f]
            if f % 2 == 0: stairs(lx, lz, "+x", b, high)
            else: stairs(hx, lz, "-x", b, high)
    for axis, at, a, e, f, ops in inner:
        wall(axis, at, a, e, y + f * high, y + (f + 1) * high - 0.22, 0.16, ops, look="inner", color="d9d2c2")
    if parapet:
        for a, c, d, e in ((x0, z0, x1, z0 + 0.2), (x0, z1 - 0.2, x1, z1), (x0, z0 + 0.2, x0 + 0.2, z1 - 0.2), (x1 - 0.2, z0 + 0.2, x1, z1 - 0.2)):
            box(a, top, c, d, top + parapet, e, "parapet", "concrete", color)
        rooftop(x0, z0, x1, z1, top, clear=lanes[-1] if roof and flights else None)
    ROOMS.append((x0, z0, x1, z1, y, floors, high, use, lanes))
    furnish(x0 + t, z0 + t, x1 - t, z1 - t, y, floors, high, use, lanes, doors, [i for i in inner], fronts or {})
    return lanes

def rooftop(x0, z0, x1, z1, top, clear=None):
    """Tanks, dishes and boxes for the sake of the skyline. Only for looks, so they stay off roofs' walking lines."""
    for _ in range(max(2, int((x1 - x0) * (z1 - z0) / 55))):
        x, z = R.uniform(x0 + 1.2, x1 - 1.2), R.uniform(z0 + 1.2, z1 - 1.2)
        if clear and clear[0] - 2 < x < clear[2] + 2 and clear[1] - 2 < z < clear[3] + 3: continue
        kind = R.choice(["tank", "dish", "dish", "vent", "antenna", "aerial", "tank"])
        if clear and kind in ("tank", "vent"): box(x - 0.55, top, z - 0.55, x + 0.55, top + 1.5, z + 0.55, "tank" if kind == "tank" else "cooler", "steel")
        else: prop(kind, x, top, z, R.uniform(0, 360))

def overlaps(a, b, pad=0.0): return a[0] < b[2] + pad and a[2] > b[0] - pad and a[1] < b[3] + pad and a[3] > b[1] - pad

# Room that missions need: points, supplies and where people arrive.
KEEP = [(-37, 58, -24, 72), (-42, 68, -38, 72), (-54, -47, -47, -32), (-47, -38, -43, -34), (30, -52, 38, -44), (30, -35, 34, -31.5), (40, -38, 44, -34), (9.5, -112, 18.5, -101)]

def furnish(x0, z0, x1, z1, y, floors, high, use, lanes, doors, inner, fronts={}):
    kinds = {
        "home": [("table", 1.5, 0.8, 0.76), ("bed", 1.0, 2.0, 0.5), ("cupboard", 1.3, 0.5, 1.9), ("sofa", 2.0, 0.85, 0.8), ("cupboard", 1.1, 0.5, 1.9)],
        "hotel": [("bed", 1.5, 2.0, 0.5), ("cupboard", 1.2, 0.55, 1.9), ("table", 1.1, 0.7, 0.76), ("sofa", 2.0, 0.85, 0.8)],
        "shop": [("counter", 2.2, 0.6, 1.0), ("shelf", 0.45, 2.4, 1.9), ("shelf", 2.2, 0.45, 1.9), ("crate", 1.0, 1.0, 1.0)],
        "school": [("desk", 1.3, 0.55, 0.76), ("desk", 1.3, 0.55, 0.76), ("desk", 1.3, 0.55, 0.76), ("cupboard", 1.2, 0.5, 1.9)],
        "store": [("crate", 1.1, 1.1, 1.1), ("crate", 2.1, 1.1, 1.2), ("shelf", 2.4, 0.6, 2.1), ("drums", 1.3, 1.3, 0.9), ("pallet", 1.2, 1.2, 1.2)],
        "none": [],
    }[use]
    if not kinds: return
    L = random.Random(int(x0 * 7 + z0 * 13))
    for f in range(floors):
        b = y + f * high; placed = []
        # Rugs and bare bulbs, which nobody can bump into.
        for _ in range(2 if use in ("home", "hotel") else 0):
            w, d = L.choice([(1.5, 2.3), (1.8, 2.8), (1.2, 1.8)]); px, pz = L.uniform(x0 + 1.8, x1 - 1.8), L.uniform(z0 + 1.8, z1 - 1.8)
            me = (px - w / 2, pz - d / 2, px + w / 2, pz + d / 2)
            if any(overlaps(me, l, 0.6) for l in lanes) or any(g == f and overlaps(me, (a, at - 0.1, e, at + 0.3) if axis == "x" else (at - 0.1, a, at + 0.3, e)) for axis, at, a, e, g, ops in inner): continue
            prop("rug", px, b, pz, L.choice([0, 0, 90, 8, -6]), 1, [w, d], L.choice(["8f4034", "3f5f70", "7a5a34", "6b3a4a"]))
        for i in range(2 if (x1 - x0) * (z1 - z0) > 230 else 1):
            px, pz = x0 + (x1 - x0) * (0.3 + 0.42 * i + L.uniform(-0.05, 0.05)), z0 + (z1 - z0) * L.uniform(0.55, 0.75)
            if L.random() < 0.8: prop("bulb", px, b + high - 0.22, pz)
        for _ in range(int((x1 - x0) * (z1 - z0) / (16 if use != "store" else 22)) + 1):
            for _ in range(14):
                kind, w, d, h = R.choice(kinds)
                if R.random() < 0.5: w, d = d, w
                wallside = kind in ("cupboard", "shelf", "bed", "sofa") or R.random() < 0.5
                x, z = R.uniform(x0 + 0.1, x1 - w - 0.1), R.uniform(z0 + 0.1, z1 - d - 0.1)
                if wallside:
                    s = R.randrange(4)
                    if s == 0: x = x0 + 0.06
                    if s == 1: x = x1 - w - 0.06
                    if s == 2: z = z0 + 0.06
                    if s == 3: z = z1 - d - 0.06
                me = (x, z, x + w, z + d)
                if any(overlaps(me, l, 1.5) for l in lanes) or any(overlaps(me, p, 1.1) for p in placed): continue
                # Keep doorways and inner walls clear.
                bad = any(overlaps(me, k) for k in KEEP) and R.random() < 0.9 or any(overlaps(me, (k[0] + 1, k[1] + 1, k[2] - 1, k[3] - 1)) for k in KEEP)
                for side, g, ds in [(s, 0, d) for s, d in doors.items()] + [(s, g, d) for (s, g), d in fronts.items()]:
                    for o in ds:
                        m, wd = o[0], o[1]
                        zone = {"n": (m - wd, z0, m + wd, z0 + 1.8), "s": (m - wd, z1 - 1.8, m + wd, z1), "w": (x0, m - wd, x0 + 1.8, m + wd), "e": (x1 - 1.8, m - wd, x1, m + wd)}[side]
                        bad |= f == g and overlaps(me, zone)
                for axis, at, a, e, g, ops in inner:
                    if g != f: continue
                    bad |= overlaps(me, (a, at - 0.1, e, at + 0.3) if axis == "x" else (at - 0.1, a, at + 0.3, e))
                    for o in ops: bad |= overlaps(me, (o[0] - 1, at - 1.3, o[0] + 1, at + 1.4) if axis == "x" else (at - 1.3, o[0] - 1, at + 1.4, o[0] + 1))
                if bad: continue
                placed.append(me)
                box(x, b, z, x + w, b + h, z + d, kind, "steel" if kind == "drums" else "wood")
                break

def house(x0, z0, x1, z1, high, y=0, color=None, look="house"):
    """A closed building: solid all through."""
    color = color or R.choice(PAINTS)
    box(x0, y, z0, x1, y + high, z1, look, "concrete", color)
    rooftop(x0, z0, x1, z1, y + high)

def yard(axis, at, a, b, y=0, high=2.3, openings=(), color="", look="yard"):
    wall(axis, at, a, b, y, y + high, 0.3, openings, look=look, mat="concrete", color=color or "cdb894")

# ---- Things in the streets ----

def car(x, z, along="z", look="car", color="", y=0):
    w, l, h = 1.8, 4.3, 1.4
    if along == "x": w, l = l, w
    box(x - w / 2, y, z - l / 2, x + w / 2, y + h, z + l / 2, look, "steel", color or R.choice(["b9b2a2", "8a3b2e", "5b7486", "d6cfbd", "6c7a5c", "c49a4a", "3e4a52"]))
def van(x, z, along="z", color="", y=0, look="van"):
    w, l, h = 2.0, 5.2, 2.2
    if along == "x": w, l = l, w
    box(x - w / 2, y, z - l / 2, x + w / 2, y + h, z + l / 2, look, "steel", color or R.choice(["d8d2c2", "7f93a0", "a9874f"]))
def bus(x, z, along="z", color="c9b27a", look="bus"):
    w, l, h = 2.5, 10.5, 2.9
    if along == "x": w, l = l, w
    box(x - w / 2, 0, z - l / 2, x + w / 2, h, z + l / 2, look, "steel", color)
def barrier(x, z, along="x", count=1, y=0):
    for i in range(count):
        d = (i - (count - 1) / 2) * 2.05
        if along == "x": box(x + d - 1, y, z - 0.3, x + d + 1, y + 0.95, z + 0.3, "barrier")
        else: box(x - 0.3, y, z + d - 1, x + 0.3, y + 0.95, z + d + 1, "barrier")
def twall(x, z, along="x", count=1, high=3.2):
    for i in range(count):
        d = (i - (count - 1) / 2) * 1.52
        if along == "x": box(x + d - 0.75, 0, z - 0.2, x + d + 0.75, high, z + 0.2, "twall")
        else: box(x - 0.2, 0, z + d - 0.75, x + 0.2, high, z + d + 0.75, "twall")
def hesco(x, z, along="x", count=1, y=0, high=1.35):
    for i in range(count):
        d = (i - (count - 1) / 2) * 1.1
        a, b = (x + d, z) if along == "x" else (x, z + d)
        box(a - 0.55, y, b - 0.55, a + 0.55, y + high, b + 0.55, "hesco", "sand")
def bags(x, z, along="x", long=2.4, high=1.05, y=0):
    w, d = (long, 0.7) if along == "x" else (0.7, long)
    box(x - w / 2, y, z - d / 2, x + w / 2, y + high, z + d / 2, "sandbags", "sand")
def crate(x, z, w=1.1, d=1.1, h=1.1, y=0): box(x - w / 2, y, z - d / 2, x + w / 2, y + h, z + d / 2, "crate", "wood")
def rubble(x, z, w=3, d=2.4, h=0.95, y=0):
    """A heap in two steps, so people and bots can climb over the low part."""
    box(x - w / 2, y, z - d / 2, x + w / 2, y + 0.32, z + d / 2, "rubble")
    box(x - w * 0.3, y + 0.32, z - d * 0.3, x + w * 0.3, y + h, z + d * 0.3, "rubbletop")
def stall(x, z, turn=0, color=""):
    w, d = (2.6, 1.0) if turn % 180 == 0 else (1.0, 2.6)
    box(x - w / 2, 0, z - d / 2, x + w / 2, 0.95, z + d / 2, "stall", "wood", color or R.choice(["b5533f", "4f7c8b", "d0a94a", "5f8a5a", "9a6a8a"]))
def planter(x, z, w=2.4, d=1.2, y=0, tree="bush"):
    box(x - w / 2, y, z - d / 2, x + w / 2, y + 0.6, z + d / 2, "planter")
    prop(tree, x, y + 0.5, z, R.uniform(0, 360), R.uniform(0.8, 1.15))
def palm(x, z, y=0, size=None):
    box(x - 0.18, y, z - 0.18, x + 0.18, y + 4, z + 0.18, "trunk", "wood")
    prop("palm", x, y, z, R.uniform(0, 360), size or R.uniform(0.85, 1.25))
def olive(x, z, y=0):
    box(x - 0.2, y, z - 0.2, x + 0.2, y + 2, z + 0.2, "trunk", "wood")
    prop("olive", x, y, z, R.uniform(0, 360), R.uniform(0.85, 1.2))
def pole(x, z, y=0, kind="pole"):
    box(x - 0.13, y, z - 0.13, x + 0.13, y + 7.5, z + 0.13, "pole", "wood")
    prop(kind, x, y, z)

# =========================================== The ground ===========================================

W, E, S, N = -100, 100, 112, -130
BANK_S, BANK_N, LIP = -9, -20, -56
STEPS = [(8, 20), (-67.5, -62.5), (49.5, 54.5)]        # where stairs cut into the retaining wall
RUN = 20 * 0.34

box(W, -3.6, BANK_S, E, 0, S, "ground")
box(W, -3.6, BANK_N, E, BED, BANK_S, "canalbed")
box(W, -3.6, LIP, E, 0, BANK_N, "ground")
x = W
for a, b in sorted(STEPS):
    box(x, -3.6, LIP - RUN, a, UP, LIP, "terrace")
    box(a, -3.6, LIP - RUN, b, 0, LIP, "ground")
    for i in range(20): box(a, 0, LIP - (i + 1) * 0.34, b, UP * (i + 1) / 20, LIP - i * 0.34, "streetstairs")
    x = b
box(x, -3.6, LIP - RUN, E, UP, LIP, "terrace")
box(W, -3.6, N, E, UP, LIP - RUN, "terrace")

# The edge of the world: nobody gets past it, and the houses in front of it hide it.
for a in ((W - 1, N - 1, W, S + 1), (E, N - 1, E + 1, S + 1), (W, N - 1, E, N), (W, S, E, S + 1)): box(a[0], -3.6, a[1], a[2], 16, a[3], "edge")

def row(along, at, depth, a, b, y=0, lows=(6.8, 7.2, 10, 10.4, 13.2)):
    """Closed houses shoulder to shoulder along an edge."""
    u = a
    while b - u > 0.5:
        w = min(R.uniform(8, 14), b - u)
        if b - u - w < 6: w = b - u
        back = R.uniform(0, 1.2); h = R.choice(lows)
        if along == "z": house(at + (back if at > 0 else 0), u, at + depth - (back if at < 0 else 0), u + w, h, y)
        else: house(u, at + (back if at > 0 else 0), u + w, at + depth - (back if at < 0 else 0), h, y)
        u += w
row("z", W, 9.5, BANK_S + 3, S); row("z", E - 9.5, 9.5, BANK_S + 3, S)
row("z", W, 9.5, LIP, BANK_N - 2); row("z", E - 9.5, 9.5, LIP, BANK_N - 2)
row("z", W, 9.5, N, LIP - 9, UP); row("z", E - 9.5, 9.5, N, LIP - 9, UP)
row("x", N, 6, W + 9.5, E - 9.5, UP)
row("x", S - 6, 6, W + 9.5, -25); row("x", S - 6, 6, -9, 39); row("x", S - 6, 6, 49, E - 9.5)
for z0, z1 in ((BANK_S, BANK_S + 3), (BANK_N - 2, BANK_N)):
    box(W, 0, z0, W + 9.5, 7, z1, "house", color="c4b294"); box(E - 9.5, 0, z0, E, 7, z1, "house", color="c4b294")
for z0, z1 in ((LIP - 9, LIP),):
    box(W, UP, z0, W + 9.5, UP + 2.4, z1, "house", color="cfae86"); box(E - 9.5, UP, z0, E, UP + 2.4, z1, "house", color="cfae86")
# Both ends of the canal run into a culvert.
box(W, BED, BANK_N, W + 4, 1.2, BANK_S, "culvert"); box(E - 4, BED, BANK_N, E, 1.2, BANK_S, "culvert")
# Roads out of town, blocked.
twall(-17, 109.2, count=11); hesco(-17, 107.6, count=14); twall(44, 109.2, count=8); hesco(44, 107.6, count=10)

# =========================================== South ===========================================

house(-88, 92, -70, 105, 10); house(-66, 90, -48, 105, 7); house(-43, 86, -26, 105, 13.2)
# The souk: a narrow covered street between shops.
house(-90.5, 62, -81, 88, 7); house(-90.5, 34, -81, 60, 10); house(-90.5, 8, -81, 32, 7)
def souk(x0, x1, face, zs):
    for i, (z0, z1, kind) in enumerate(zs):
        if kind == "open":
            front = {face: [shopfront((z0 + z1) / 2, min(3.4, z1 - z0 - 1.6))]}
            if i % 2 == 0: front["w" if face == "e" else "e"] = [door(z0 + 2)]
            shell(x0, z0, x1, z1, 0, 1, front, roof=False, use="shop", parapet=0.9)
        else: house(x0, z0, x1, z1, kind)
souk(-76, -66, "e", [(76, 84, "open"), (66, 76, 7), (58, 66, "open"), (50, 58, "open"), (36, 46, 10), (28, 36, "open"), (14, 28, 7)])
souk(-60, -50, "w", [(72, 84, 10), (64, 72, "open"), (56, 64, "open"), (46, 56, 7), (38, 46, "open"), (26, 34, "open"), (14, 26, 10)])
for z0, z1 in ((74, 83), (57, 70), (39, 52), (18, 33)): prop("reeds", -63, 3.55, (z0 + z1) / 2, to=[7.4, z1 - z0])
for z in (80, 71, 62.5, 54, 44, 35, 24): prop("clothshade", -63, 3.1, z, R.choice([0, 0, 90]), to=[5.8, 2.4], color=R.choice(["a5523c", "c9a24e", "5d7f7a", "d8ccb0", "8a5a6a"]))
for x, z, t in ((-64.9, 79, 90), (-61.2, 68.2, 90), (-64.9, 60, 90), (-61.2, 50, 90), (-64.8, 41, 90), (-61.1, 30, 90), (-64.9, 20, 90)): stall(x, z, t)
for x, z in ((-61, 75), (-65, 53.5), (-61.2, 37)): crate(x, z, 1, 1, 1)
# The hotel, three storeys over the boulevard.
shell(-45, 56, -25, 74, 0, 3, {"e": [door(65, 2.2, 2.5, "arch")], "w": [door(70)], "s": [door(-40)], "n": [door(-30)]}, "d9bd92", use="hotel",
      inner=[("z", -36, 59.5, 73.7, 0, [door(68, 1.5)]), ("x", 66, -36, -25.3, 1, [door(-33), door(-28)]), ("z", -36, 60.3, 73.7, 1, [door(64), door(71)]), ("x", 66, -44.7, -36, 2, [door(-41)]), ("z", -34, 60, 73.7, 2, [door(63), door(70)])],
      fronts={("e", 1): [(61, 1.4, 0, 2.25, "balcony"), (69, 1.4, 0, 2.25, "balcony")], ("e", 2): [(65, 1.4, 0, 2.25, "balcony")]})
prop("sign", -24.9, 7.6, 65, 90, 1, [6.5, 1.1], "a5523c")
house(-45, 77, -25, 83, 7)
house(-46, 34, -26, 53, 10, color="c9a07c")
# The cafe on the square.
shell(-46, 12, -26, 29, 0, 2, {"e": [shopfront(16, 2.6), shopfront(21, 2.6), door(26)], "w": [door(20)], "s": [door(-36)]}, "e3d0ab", use="home",
      inner=[("z", -35, 12.3, 28.7, 0, [door(25, 1.5)]), ("x", 21, -45.7, -26.3, 1, [door(-30), door(-42)])], fronts={("e", 1): [(17, 1.4, 0, 2.25, "balcony"), (24, 1.4, 0, 2.25, "balcony")]})
for z in (15.5, 21, 26): prop("awning", -25.6, 2.75, z, 90, 1, [3.2, 1.5], R.choice(["a5523c", "5d7f7a"]))
house(-46, -1, -28, 9, 7)

# The fuel station.
slab(4, 76, 24, 90, 5.0, 0.5, look="canopy", mat="steel")
for x in (7, 21):
    for z in (79, 87): box(x - 0.25, 0, z - 0.25, x + 0.25, 4.5, z + 0.25, "column", "concrete")
for z in (79.6, 86.4):
    for x in (11, 17): box(x - 0.45, 0.18, z - 0.3, x + 0.45, 1.75, z + 0.3, "pump", "steel", "b5533f")
    box(8.5, 0, z - 0.6, 19.5, 0.18, z + 0.6, "kerb")
shell(28, 84, 38, 98, 0, 1, {"w": [door(88), (93.5, 2.8, 0.9, 2.5, "window")], "n": [door(33)]}, "d8c7a8", roof=False, use="shop")
box(25.2, 0, 97, 27.4, 2.3, 99.4, "skip", "steel", "5b7486")
house(-8, 53, 10, 64, 7, color="d3b9a0"); house(14, 53, 36, 64, 10, color="c8b8a2")
box(0, 0, 96, 6.2, 2.6, 98.5, "container", "steel", "7a4a3a"); box(-5, 0, 92, 1.1, 2.6, 94.5, "container", "steel", "4f7c8b")
car(9.3, 83, "x", "burnt"); van(1.5, 84.5, "z"); car(-4, 76, "x"); car(26, 74, "x", "burnt"); car(20, 97, "z"); barrier(4, 70.5, "x", 4); barrier(-7.4, 87, "z", 3)
bags(11, 74, "x", 3); bags(24.8, 90.5, "z", 2.4); crate(29.5, 82.6, 1.4, 1, 1.2); crate(36, 82.8, 1, 1, 1)
for x, z in ((27, 81.5), (9.5, 93), (37.4, 70)): box(x - 0.6, 0, z - 0.6, x + 0.6, 0.9, z + 0.6, "drums", "steel")

# The boulevard: what is left of a convoy and a checkpoint.
bus(-15.2, 84, "z"); bus(-20, 62, "x", "a86a4a", "burntbus"); car(-21.5, 93, "z"); car(-12, 97, "z", "burnt"); car(-21.8, 76, "z", "burnt"); van(-12.2, 70, "z"); car(-13, 56.5, "x")
barrier(-20.5, 88, "x", 2); barrier(-12.4, 77.5, "x", 2); hesco(-22.4, 69, "x", 2); hesco(-12, 65, "x", 3); bags(-18, 72.5, "x", 2.6)
rubble(-22.5, 54.5, 4, 3.2, 1.1); rubble(-10.5, 90, 2.6, 3)
for z in (100, 82, 64): planter(-17, z - 4.5, 1.2, 3, tree="bush")

# The depot hall, with its roof half gone.
X0, Z0, X1, Z1 = 52, 74, 86, 102
wall("x", Z0, X0, X1, 0, 6.4, 0.4, [(60, 5, 0, 4.4, "gate"), (77, 5, 0, 4.4, "gate")], mat="concrete", color="b9a98f", outward=-1)
wall("x", Z1 - 0.4, X0, X1, 0, 6.4, 0.4, [(69, 1.6, 0, 2.3, "door")], mat="concrete", color="b9a98f")
wall("z", X0, Z0 + 0.4, Z1 - 0.4, 0, 6.4, 0.4, [(80, 2.4, 2.8, 4.6, "grille"), (88, 5, 0, 4.4, "gate"), (96, 2.4, 2.8, 4.6, "grille")], mat="concrete", color="b9a98f", outward=-1)
wall("z", X1 - 0.4, Z0 + 0.4, Z1 - 0.4, 0, 6.4, 0.4, [(80, 2.4, 2.8, 4.6, "grille"), (88, 1.6, 0, 2.3, "door"), (96, 2.4, 2.8, 4.6, "grille")], mat="concrete", color="b9a98f")
slab(X0, Z0, X1, Z1, 6.65, 0.25, [(58, 79, 64, 86), (72, 84, 81, 91), (62, 93, 69, 98)], "tinroof", "steel")
for x in (60, 69, 78):
    for z in (83.5, 92.5): box(x - 0.25, 0, z - 0.25, x + 0.25, 6.4, z + 0.25, "column", "steel")
bus(64.5, 89, "z", "b9a27a"); bus(74, 81, "x", "8fa0a0", "burntbus"); van(81, 95, "z"); crate(56, 78, 2.1, 1.1, 1.2); crate(57, 98, 1.1, 2.1, 1.2); crate(70.6, 96.5, 1.1, 1.1, 1.1); rubble(76.5, 88, 5, 4, 1.0); rubble(61, 82.5, 3.6, 3, 0.9)
box(83.2, 0, 76, 85, 1.0, 79.5, "counter", "steel"); box(53, 0, 91.5, 54.6, 0.9, 93.1, "drums", "steel")
house(52, 53, 70, 66, 7); house(74, 53, 90.5, 68, 10)
car(44, 96, "z"); car(41.4, 82, "z", "burnt"); van(46.4, 73, "z"); barrier(44, 88, "x", 2); bags(45.6, 64, "x", 2.6); rubble(40.6, 60, 2.6, 3.2)

# =========================================== The square ===========================================

box(-4.2, 0, 28, 0.2, 0.5, 32.4, "plinth"); box(-3.6, 0.5, 28.6, -0.4, 19, 31.8, "clocktower", color="d8c7a8")
box(8, 0, 32, 14, 0.75, 38, "fountain")
for x, z, t in ((-18, 44, 0), (-13, 44, 0), (-18, 39.5, 0), (-13, 39.5, 0), (-17.5, 21, 90), (-17.5, 16.5, 90), (2, 45, 0), (7, 45, 0), (2, 41, 0), (18, 45, 90), (21.5, 41, 90), (18, 40.5, 90), (17, 18, 0), (21.5, 18, 0), (17, 22.4, 0)): stall(x, z, t)
car(-8.5, 47.5, "x", "burnt"); car(3.6, 23.5, "z"); van(-9.5, 22, "x"); car(22.5, 30, "z", "burnt"); bus(8.5, 15, "x", "8f6a4a", "burntbus")
hesco(2, 35.8, "x", 2); bags(-7, 30.5, "z", 2.6); bags(-2, 35.6, "x", 2.6); bags(13, 27, "x", 2.6); barrier(-20.5, 33, "x", 2); barrier(23, 24.5, "x", 2); rubble(-21.5, 48.5, 4, 3.4, 1.1); rubble(14.5, 49, 3.4, 2.8, 1)
crate(-11, 36, 1.1, 1.1, 1.1); crate(-12.2, 36, 1, 1, 0.9); crate(24.3, 46, 1.2, 1.2, 1.2); crate(-3, 15.5, 2.1, 1.1, 1.1); crate(-23, 24, 1, 1.1, 1)
for x, z in ((-8, 38), (16, 31.5), (-12, 28.5), (6, 28)): planter(x, z, 2.2, 1.3, tree="bush")
for x, z in ((-20, 28), (-6, 14), (20.5, 36), (11, 42)): palm(x, z)
house(-22, -2, 5, 8, 10, color="d3b9a0"); house(23, -2, 39, 8, 7, color="dcc08a")
house(28, 34, 40, 51, 10, color="cfae86")
# Flats beside the square, one front torn open by a blast.
shell(28, 11, 40, 31, 0, 3, {"w": [door(16), door(27, 3.2, 2.6, "breach")], "e": [door(20)]}, "c8b8a2", use="home",
      inner=[("x", 20, 28.3, 39.7, 0, [door(31), door(37)]), ("x", 21, 28.3, 39.7, 1, [door(32)]), ("x", 21, 28.3, 39.7, 2, [door(35)])],
      fronts={("w", 1): [(27, 3.6, 0, 2.6, "breach")], ("w", 2): [(17, 1.4, 0, 2.25, "balcony")]})
rubble(26, 27.5, 3.4, 4.4, 1.0)

# =========================================== Houses and gardens, east ===========================================

house(70, 36, 90.5, 50, 7); house(52, 15, 64, 27, 7, color="dcc08a"); house(52, -2, 66, 8, 7)
shell(52, 36, 64, 48, 0, 2, {"s": [door(61)], "n": [door(61)], "e": [door(45)]}, "d8c7a8", inner=[("z", 59, 39.5, 47.7, 0, [door(42)])])
shell(74, 8, 88, 22, 0, 2, {"s": [door(84)], "w": [door(19)], "n": [door(85)]}, "cfae86", inner=[("x", 15, 82, 87.7, 0, [door(84.5)]), ("z", 81, 12, 21.7, 1, [door(18)])])
yard("x", 31.5, 68, 90.5, openings=[(78, 2, 0, 2.3, "yardgate")]); yard("z", 68, 10, 31.5, openings=[(24, 2, 0, 2.3, "yardgate")]); yard("x", 10, 68, 74, openings=())
yard("z", 66, 36, 50, openings=[(41, 1.8, 0, 2.3, "yardgate")]); yard("x", -2, 70, 90.5, openings=[(80, 2.4, 0, 2.3, "yardgate")]); yard("z", 70, -1.7, 10, openings=[(4, 1.8, 0, 2.3, "yardgate")])
for x, z in ((71, 28.5), (88, 27), (72, 13), (87, 3), (76, 1.5), (82.5, 29)): (palm if R.random() < 0.5 else olive)(x, z)
for x, z in ((77, 26), (85.5, 25), (73, 4.5)): planter(x, z, 2.6, 1.4)
box(78.6, 0, 27, 80.4, 0.8, 28.8, "well"); crate(70.5, 21, 1, 1, 1); crate(83.6, 5, 1.2, 1.2, 1.1)
car(45.3, 38, "z"); car(44, 17, "z", "burnt"); van(50, 31.5, "x"); barrier(46.5, 50, "x", 2); bags(43, 9.5, "x", 2.6); rubble(41.5, 27, 2.4, 3.6); crate(48.8, 23, 1.1, 1.1, 1.1); crate(49, 5, 1.1, 2.1, 1.2)
car(60, 32, "x"); crate(67, 52, 1.1, 1, 1)

# =========================================== The canal ===========================================

def rail(a, b, z, gaps=()):
    u = a
    for g0, g1 in sorted(gaps) + [(b, b)]:
        box(u, 0, z, g0, 0.85, z + 0.3, "canalrail"); u = g1
SOUTH_GAPS = [(-73, -67), (7, 21), (55.8, 59.2), (-42, -40.4), (76, 77.6)]
NORTH_GAPS = [(-73, -67), (7, 21), (55.8, 59.2), (-88, -86.4), (34, 35.6)]
rail(-90.5, 90.5, BANK_S, SOUTH_GAPS); rail(-90.5, 90.5, BANK_N - 0.3, NORTH_GAPS)
def bridge(x0, x1, look, thick, piers):
    box(x0, -thick, BANK_N, x1, 0, BANK_S, look)
    for a in (x0, x1 - 0.3): box(a, 0, BANK_N, a + 0.3, 0.9, BANK_S, look + "rail", "steel" if look == "footbridge" else "concrete")
    for z in piers: box(x0 + 0.3, BED, z - 0.5, x1 - 0.3, -thick, z + 0.5, "pier")
bridge(7, 21, "bridge", 0.5, (-14.5,)); bridge(-73, -67, "oldbridge", 0.55, (-16.5, -12.5)); bridge(55.8, 59.2, "footbridge", 0.25, ())
def down(x, z, way): stairs(x, z, way, BED, -BED, 1.5, look="stairs")
# Steps along the walls of the canal. Each reaches the road at the gap in the rail.
down(-47.2, BANK_S - 1.5, "+x"); box(-42.25, BED, BANK_S - 1.5, -40.4, 0, BANK_S, "stairs")
down(70.8, BANK_S - 1.5, "+x"); box(75.75, BED, BANK_S - 1.5, 77.6, 0, BANK_S, "stairs")
down(-79.6, BANK_N, "-x"); box(-88, BED, BANK_N, -84.55, 0, BANK_N + 1.5, "stairs")
down(28.9, BANK_N, "+x"); box(33.85, BED, BANK_N, 35.6, 0, BANK_N + 1.5, "stairs")
car(-30, -15, "x", "burnt", y=BED); car(48, -13, "x", "burnt", y=BED); rubble(-8, -12, 4, 3.4, 1.0, BED); rubble(30, -14.5, 4.4, 3, 1.1, BED); rubble(-55, -15, 4, 3.6, 1.0, BED); rubble(66, -15.4, 3.6, 3, 1.0, BED); crate(-20, -17.6, 1.2, 1.2, 1.1, BED); crate(4, -18, 1.2, 1.2, 1.1, BED)
bags(0, -14, "z", 2.6, 1.05, BED); bags(40, -15, "z", 2.6, 1.05, BED); bags(-62, -13, "z", 2.6, 1.05, BED)
car(14, -5, "x", "burnt"); hesco(9.4, -11, "x", 2); hesco(18.6, -17.5, "x", 2); barrier(13, -14.5, "x", 2); bags(11, -22.5, "x", 2.6); bags(17.5, -22.5, "x", 2.6)
car(-34, -5, "x"); van(30, -5.4, "x"); car(64, -5, "x", "burnt"); crate(-58, -4.5, 1.1, 1.1, 1.1); rubble(-50, -5, 3.4, 2.6); car(-52, -24, "x"); car(40, -24.5, "x"); crate(68, -24, 2.1, 1.1, 1.2); rubble(-12, -23.4, 3.4, 2.4)
for x in (-80, -62, -20, 44, 82): olive(x, -7.2)

# =========================================== The khan ===========================================
# An old inn for caravans: two storeys of rooms around a yard, with a gallery running round the upper one.
X0, Z0, X1, Z1 = -34, -54, 4, -28; T = 0.5; IN = 5.6; H = 3.4; KC = "cdb088"
ix0, iz0, ix1, iz1 = X0 + IN, Z0 + IN, X1 - IN, Z1 - IN
for f in range(2):
    b = f * H; up = [(u, 1.0, 1.05, 2.3, "narrow") for u in ()]
    def slits(a, e, d=()): return windows(a, e, d, 4.2, (0.8, 1.1, 2.3, "narrow"), 0.1)
    wall("x", Z1 - T, X0, X1, b, b + H - 0.25, T, slits(X0, X1, [door(-15, 3.2, 2.9, "bigarch")] if f == 0 else []), "khan", "concrete", KC)
    wall("x", Z0, X0, X1, b, b + H - 0.25, T, slits(X0 + 9, X1, [door(-20)] if f == 0 else []), "khan", "concrete", KC, -1)
    wall("z", X0, Z0 + T, Z1 - T, b, b + H - 0.25, T, slits(Z0 + T + 5, Z1 - T, [door(-36)] if f == 0 else []), "khan", "concrete", KC, -1)
    wall("z", X1 - T, Z0 + T, Z1 - T, b, b + H - 0.25, T, slits(Z0 + T, Z1 - T, [door(-41, 2.4, 2.8, "bigarch")] if f == 0 else []), "khan", "concrete", KC)
run = 19 * 0.33
slab(X0, Z0, X1, Z1, H, 0.25, [(ix0, iz0, ix1, iz1), (X0 + T + 1.3, Z0 + T, X0 + T + 1.3 + run, Z0 + T + 1.6), (X1 - T - 1.3 - run, Z1 - T - 1.6, X1 - T - 1.3, Z1 - T)], "slab")
slab(X0, Z0, X1, Z1, 2 * H, 0.25, [(ix0, iz0, ix1, iz1), (X0 + T + 1.3, Z0 + T + 1.6, X0 + T + 1.3 + run, Z0 + T + 3.2)], "roof")
stairs(X0 + T + 1.3, Z0 + T, "+x", 0, H, 1.6); stairs(X1 - T - 1.3, Z1 - T - 1.6, "-x", 0, H, 1.6); stairs(X0 + T + 1.3 + run, Z0 + T + 1.6, "-x", H, H, 1.6)
# Arches round the yard: pillars below, pillars and a low wall above.
def ring(step):
    u = ix0
    k = round((ix1 - ix0) / step)
    for i in range(k + 1):
        for z in (iz0 - 0.5, iz1): yield ix0 + (ix1 - ix0) * i / k, z, "x", i
    k = round((iz1 - iz0) / step)
    for i in range(1, k):
        for x in (ix0 - 0.5, ix1): yield x, iz0 + (iz1 - iz0) * i / k, "z", i
for x, z, along, i in ring(3.35):
    for f in range(2):
        a = (x - 0.25, z, x + 0.25, z + 0.5) if along == "x" else (x, z - 0.25, x + 0.5, z + 0.25)
        box(a[0], f * H, a[1], a[2], f * H + H - 0.25, a[3], "khanpillar", "concrete", KC)
for z in (iz0 - 0.3, iz1): box(ix0 - 0.3, H, z, ix1 + 0.3, H + 0.85, z + 0.3, "khanrail", "concrete", KC)
for x in (ix0 - 0.3, ix1): box(x, H, iz0, x + 0.3, H + 0.85, iz1, "khanrail", "concrete", KC)
# Rooms behind the arches: cross walls with doors, leaving the walk along the arches open.
for f in range(2):
    for x in (-23.4, -8):
        wall("z", x, Z0 + T, iz0 - 2.2, f * H, f * H + H - 0.25, 0.25, [], "inner", "plaster", "d9cdb6")
        if x != -8: wall("z", x, iz1 + 2.2, Z1 - T, f * H, f * H + H - 0.25, 0.25, [], "inner", "plaster", "d9cdb6")
for a, c, d, e in ((X0, Z0, X1, Z0 + 0.3), (X0, Z1 - 0.3, X1, Z1), (X0, Z0 + 0.3, X0 + 0.3, Z1 - 0.3), (X1 - 0.3, Z0 + 0.3, X1, Z1 - 0.3)): box(a, 2 * H, c, d, 2 * H + 0.9, e, "parapet", "concrete", KC)
box(-17, 0, -42.8, -13, 0.75, -39.2, "fountain"); palm(-25, -44); palm(-5, -37.5)
crate(-21.5, -37, 1.1, 2.1, 1.2); crate(-9, -45, 2.1, 1.1, 1.2); crate(-26, -38, 1.1, 1.1, 1.1); bags(-15, -36, "x", 2.6); bags(-8.5, -40, "z", 2.4); van(-22.5, -46, "x", "a9874f"); crate(-30, -32, 1.1, 1.1, 1.1); crate(-12, -51.5, 2.1, 1.1, 1.2); crate(0, -49, 1.1, 1.1, 1.1); crate(-31, -43, 1.1, 1.1, 1.1, H); crate(-4, -51.4, 1.1, 1.1, 1.1, H); crate(-19, -30.4, 1.6, 1, 1.0, H)

# The school, the workshop and the streets round them.
shell(26, -52, 48, -31, 0, 2, {"w": [door(-36, 1.8, 2.4)], "s": [door(37, 2, 2.5, "arch")], "e": [door(-45)], "n": [door(40)]}, "dcc08a", use="school",
      inner=[("x", -41.5, 26.3, 47.7, 0, [door(31), door(43)]), ("z", 37, -51.7, -41.5, 0, [door(-44)]), ("x", -41.5, 26.3, 47.7, 1, [door(36), door(44)]), ("z", 38, -41.3, -31.3, 1, [door(-36)])])
house(59, -54.5, 74, -41, 7); house(59, -37, 74, -27, 10); house(78, -54.5, 90.5, -27, 7)
shell(-60, -52, -41, -31, 0, 1, {"s": [(-50, 4.4, 0, 3.6, "gate")], "e": [door(-36)], "w": [(-42, 4, 0, 3.6, "gate")], "n": [door(-46)]}, "b9a98f", roof=False, high=5.2, use="store", kind="grille")
house(-90.5, -54.5, -70, -43, 7); house(-90.5, -39, -72, -27, 10)
car(14, -29, "z"); van(11, -44, "z"); car(17.5, -50, "z", "burnt"); bags(14, -36.5, "x", 2.8); hesco(18.4, -40.5, "x", 2); barrier(10, -33, "x", 1); rubble(18.6, -31.5, 2.6, 3); crate(9.2, -52, 1.1, 1.1, 1.1); bags(14, -54, "x", 3)
car(52, -38, "z", "burnt"); barrier(52, -47, "x", 2); car(76, -48, "z"); crate(-64, -48, 1.1, 1.1, 1.1); car(-65, -36, "z"); bags(-65.5, -53.6, "x", 2.2); rubble(-38, -46, 3, 3.4); crate(-37.4, -33, 1.1, 1.1, 1.1)

# =========================================== The upper town ===========================================

def ledge(a, b):
    box(a, UP, LIP - 0.35, b, UP + 0.9, LIP, "canalrail", color="cdb088")
x = -90.5
for a, b in sorted(STEPS):
    ledge(x, a)
    for w in (a - 0.35, b): box(w, UP, LIP - RUN, w + 0.35, UP + 0.9, LIP - 0.35, "canalrail", color="cdb088")
    x = b
ledge(x, 90.5)
U = UP
house(-90.5, -94, -73, -73, 7, U); house(-45, -90, -23, -75, 7, U, "d3b9a0"); house(-90.5, -124, -71, -99, 10, U); house(-64, -124, -42, -100, 7, U); house(-38, -124, -22, -96, 10, U)
shell(-66, -92, -50, -76, U, 2, {"s": [door(-56)], "e": [door(-88)], "w": [door(-80)]}, "cfae86", inner=[("z", -58, -91.7, -76.3, 0, [door(-86), door(-79)]), ("x", -84, -65.7, -50.3, 1, [door(-54)])])
house(46, -92, 63, -75, 7, U); house(46, -124, 64, -99, 7, U, "c9a07c"); house(70, -124, 90.5, -99, 10, U)
shell(70, -93, 84, -77, U, 2, {"s": [door(80)], "n": [door(81)], "w": [door(-82)]}, "e3d0ab", inner=[("x", -85, 70.3, 83.7, 0, [door(79)]), ("z", 77, -92.7, -77.3, 1, [door(-81)])])
# The governor's house, in a walled garden.
GX0, GZ0, GX1, GZ1 = -16, -123.6, 42, -74
yard("x", GZ1 - 0.3, GX0, GX1, U, 3.4, [(14, 5, 0, 3.4, "irongate")], "d8c7a8", "compound"); yard("z", GX0, GZ0, GZ1 - 0.3, U, 3.4, [(-96, 2.4, 0, 2.5, "irondoor")], "d8c7a8", "compound"); yard("z", GX1 - 0.3, GZ0, GZ1 - 0.3, U, 3.4, [(-88, 4.2, 0, 3.4, "breach")], "d8c7a8", "compound")
rubble(42.4, -88, 3.4, 4.6, 0.95, U)
G = U + 0.36
box(-1, U, -117, 29, G, -98, "plinth"); 
for i in range(2): box(9, U, -98 + 0.34 * i, 19, U + 0.18 * (2 - i) - 0.0, -98 + 0.34 * (i + 1), "streetstairs") if i else box(9, U, -98, 19, U + 0.18, -97.66, "streetstairs")
shell(0, -116, 28, -101, G, 2, {"s": [door(14, 2.4, 2.6, "arch"), door(4.5), door(23.5)], "n": [door(20)], "w": [door(-105)], "e": [door(-108)]}, "e8dcc0", use="hotel", high=3.6, every=2.8,
      inner=[("z", 9, -112.4, -101.3, 0, [door(-104.5, 1.6)]), ("z", 19, -115.7, -101.3, 0, [door(-104.5, 1.6), door(-112)]), ("x", -109, 9.2, 19, 0, [door(14, 2)]), ("z", 10, -112, -101.3, 1, [door(-106)]), ("z", 18, -115.7, -101.3, 1, [door(-106)])],
      fronts={("s", 1): [(14, 2.0, 0, 2.6, "arch"), (9.0 - 3, 1.4, 0, 2.4, "arch"), (22, 1.4, 0, 2.4, "arch")]})
# Its porch: pillars carrying a terrace over the front steps.
for x in (1.2, 6.2, 10.8, 17.2, 21.8, 26.8): box(x - 0.3, G, -98.9, x + 0.3, G + 3.38, -98.3, "porchpillar", "concrete", "e8dcc0")
slab(0, -101, 28, -98.1, G + 3.6, 0.22)
box(0, G + 3.6, -98.4, 28, G + 4.5, -98.1, "balustrade", "concrete", "e8dcc0")
for a in (0, 27.7): box(a, G + 3.6, -101, a + 0.3, G + 4.5, -98.4, "balustrade", "concrete", "e8dcc0")
box(11, U, -90, 17, U + 0.75, -84, "fountain")
for x, z in ((-8, -82), (-8, -92), (-9, -112), (4, -80), (24, -80), (36, -81), (36, -95), (36, -113), (-8, -119)): (palm if R.random() < 0.65 else olive)(x, z, U)
for x, z in ((3, -88), (25, -88), (3, -93.5), (25, -93.5)): planter(x, z, 4.2, 1.3, U)
bags(14, -80, "x", 3, 1.05, U); bags(8.5, -96, "x", 2.6, 1.05, U); bags(20, -96, "x", 2.6, 1.05, U); hesco(-2, -96.6, "z", 2, U); hesco(31, -97, "z", 2, U); crate(33, -104, 2.1, 1.1, 1.2, U); crate(-6, -104, 1.1, 2.1, 1.2, U); van(33.5, -90, "z", "7f93a0", U); car(-10, -87, "z", "car", "", U); car(30, -120, "x", "car", "", U)
# Streets of the upper town.
car(-5, -66, "x", "burnt", "", U); van(28, -65.5, "x", "", U); car(-40, -67, "x", "car", "", U); car(60, -68, "x", "car", "", U); rubble(-26, -61, 3.6, 3, 1.0, U); rubble(38, -60.5, 3.4, 3, 1.0, U)
bags(4, -60, "x", 2.6, 1.05, U); bags(24, -60, "x", 2.6, 1.05, U); bags(-60, -60.5, "x", 2.6, 1.05, U); bags(47, -60.5, "x", 2.6, 1.05, U); barrier(14, -70.5, "x", 2, U); crate(-70, -66, 1.1, 1.1, 1.1, U); crate(66, -64, 1.1, 1.1, 1.1, U); crate(-47.5, -96, 1.1, 2.1, 1.2, U); crate(-19, -84, 1.1, 1.1, 1.1, U); crate(44, -108, 1.1, 1.1, 1.1, U); car(66.8, -110, "z", "burnt", "", U); car(-68, -108, "z", "car", "", U); bags(-19, -94, "x", 2.2, 1.05, U)
for x, z in ((-82, -64), (-35, -64), (80, -64), (36, -68)): olive(x, z, U)

# =========================================== Wires, washing and the rest ===========================================

POLES = [[(-8.7, 104, 0), (-8.7, 86, 0), (-8.7, 68, 0), (-7, 51, 0), (-23.3, 31.6, 0), (-23.3, 11, 0)],
         [(40.2, 104, 0), (40.2, 86, 0), (40.2, 67.5, 0), (41, 52, 0), (41, 32.5, 0), (41, 9.5, 0), (41, -7, 0)],
         [(6.2, -21.5, 0), (22, -28, 0), (22, -42, 0), (22, -54, 0)],
         [(-88, -57.5, U), (-70, -57.5, U), (-46, -57.5, U), (-24, -57.5, U), (2, -57.5, U), (30, -57.5, U), (57, -57.5, U), (80, -57.5, U)],
         [(-80, 90, 0), (-80, 70, 0), (-80, 46, 0), (-80, 24, 0), (-80, 2, 0)]]
for line in POLES:
    for i, (x, z, y) in enumerate(line):
        pole(x, z, y)
        if i:
            a = line[i - 1]
            for side in (-0.7, 0, 0.7):
                north = abs(a[1] - z) > abs(a[0] - x)
                dx, dz = (side, 0) if north else (0, side)
                prop("wire", a[0] + dx, a[2] + 7.1, a[1] + dz, to=[x + dx, y + 7.1, z + dz], size=R.uniform(0.5, 1.1))
def wire(x0, y0, z0, x1, y1, z1, sag=1, kind="wire"): prop(kind, x0, y0, z0, to=[x1, y1, z1], size=sag)
for a in ((-25, 8.6, 58, -8.5, 6.2, 56), (-25, 6, 70, -9, 7, 68), (-26, 8.5, 90, -8.7, 7.1, 86), (-26, 8, 46, -3.5, 12, 31), (-0.4, 12, 31, 28, 8, 40), (-0.4, 13, 30, 28, 8.2, 20), (-26, 5.6, 20, -3.6, 11, 29), (4, 5.8, -36, 26, 5.5, -34), (4, 6, -48, 26, 5.8, -46), (40, 8, 38, 52, 6.6, 44), (40, 9, 14, 52, 6.6, 18), (-25, 5.5, 62, -8, 6.5, 58)): wire(*a, R.uniform(0.7, 1.6))
for a in ((-26, 5.4, 26, -3.6, 8, 31, 1.2), (-0.4, 8, 30, 28, 5.8, 24, 1.5), (-0.4, 8, 29, 17, 6.6, 8, 1.2), (-26, 5.2, 14, -7, 6.5, 8, 0.8), (-28.4, 6.2, -44.5, -1.6, 6.2, -38, 1.5), (-20, 6.2, -33.6, -9, 6.2, -48.4, 1.1)): wire(*a[:6], a[6], "bulbs")
for a in ((-46, 6.5, 40, -50, 6.6, 41, 0.3), (-46, 5.2, 44, -50, 5.4, 44, 0.3), (-46, 5.5, 18, -50, 5.6, 19, 0.3), (40, 6.2, 44, 52, 5.4, 41, 0.6), (40, 5.8, 24, 52, 5.8, 22, 0.6), (-45, 6.2, 79, -60, 6.4, 78, 0.7), (64, 5.5, 20, 74, 5.2, 16, 0.5), (-45, U + 5.5, -80, -50, U + 5.6, -81, 0.3), (-81, 5.8, 50, -76, 5.6, 44, 0.3), (-81, 5.6, 72, -76, 5.6, 70, 0.3), (63, U + 5.8, -84, 70, U + 5.4, -84, 0.4)): wire(*a[:6], a[6], "washing")
for x, z, t, y in ((-24.4, 100, 90, 0), (-24.4, 80, 90, 0), (-9.6, 92, 270, 0), (-9.6, 74, 270, 0), (-24.2, 40, 90, 0), (26.6, 44, 270, 0), (26.6, 14, 270, 0), (6.4, 2, 90, 0), (21.6, 2, 270, 0), (7.6, -30, 90, 0), (21, -46, 270, 0), (40.6, 74, 90, 0), (48.6, 92, 270, 0), (48.6, 40, 270, 0), (48.6, 12, 270, 0), (6, -70, 0, U), (24, -70, 0, U), (-48, -70, 0, U), (62, -70, 0, U)): prop("streetlamp", x, y, z, t)
# Bulbs along the khan's galleries.
for f in (0, 3.4):
    for x in (-27, -18.6, -11.4, -3): prop("bulb", x, f + 3.13, -32); prop("bulb", x, f + 3.13, -50)
    prop("bulb", -30, f + 3.13, -41); prop("bulb", 0, f + 3.13, -41)
# Distant smoke, and what still burns close by.
prop("column", 130, 0, -170, size=1.6); prop("column", -190, 0, 40, size=1.1); prop("column", 20, 0, -260, size=2.2)
for x, y, z, s in ((-20, 0.9, 62, 1), (9.3, 0.7, 83, 0.6), (8.5, 0.9, 15, 1), (52, 0.5, -38, 0.6), (-5, U + 0.5, -66, 0.7), (48, BED + 0.5, -13, 0.5)): prop("fire", x, y, z, size=s)

if __name__ == "__main__":
    out = {"id": "map.district", "name": "District", "walk_to": 14, "boxes": BOXES, "props": PROPS}
    with open(sys.argv[1], "w") as f:
        f.write("// Made by tools/make_district.py, so change that rather than this.\n{\n")
        f.write(f'  "id": "map.district",\n  "name": "District",\n  "walk_to": 14,\n  "boxes": [\n')
        f.write(",\n".join("    " + json.dumps(b) for b in BOXES))
        f.write("\n  ],\n  \"props\": [\n" + ",\n".join("    " + json.dumps(p) for p in PROPS) + "\n  ]\n}\n")
    print(len(BOXES), "boxes,", len(PROPS), "props")
