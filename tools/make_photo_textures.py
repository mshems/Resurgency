"""Turns photographs into the district's surface textures. Needs numpy, scipy and pillow.
Usage: python3 tools/make_photo_textures.py SOURCES game/look
SOURCES holds the unpacked "Free urban textures" packs by Scouser from OpenGameArt (CC0, public domain): rendered walls, walls brick and stone
parts 1 and 2, ground, wood, metal, doors and gates, fans vents grates, waste. Any folder layout will do; files are found by name.
Each surface becomes NAME_c.webp (color, with height in alpha) and NAME_n.webp (normal x, normal y, roughness, shade), like those of make_textures.py."""
import os, sys
import numpy as np
from concurrent.futures import ProcessPoolExecutor
from PIL import Image, ImageDraw, ImageFont
from scipy.ndimage import gaussian_filter

SRC, OUT = sys.argv[1], sys.argv[2]
FILES = {f: os.path.join(d, f) for d, _, fs in os.walk(SRC) for f in fs}

def load(name, size=None, crop=None):
    im = Image.open(FILES[name + ".png"]).convert("RGB")
    if crop: im = im.crop([int(v * s) for v, s in zip(crop, im.size * 2)])
    if size: im = im.resize(size, Image.LANCZOS)
    return np.asarray(im).astype(np.float32) / 255

def blur(v, s, wrap=True): return gaussian_filter(v, (s, s, 0) if v.ndim == 3 else s, mode="wrap" if wrap else "nearest")

def tile(im, edge=0.1):
    """Fades each edge into the far side, so the picture repeats without a seam."""
    for axis in (0, 1):
        im = np.moveaxis(im, axis, 0)
        n = len(im); k = int(n * edge)
        t = np.linspace(0, 1, k)[:, None, None]; t = t * t * (3 - 2 * t)
        head = im[:k] * t + im[n - k:] * (1 - t)
        im = np.concatenate([head, im[k:n - k]])
        im = np.moveaxis(im, 0, axis)
    return im

def resize(im, w, h): return np.stack([np.asarray(Image.fromarray(im[..., i]).resize((w, h), Image.LANCZOS)) for i in range(im.shape[2])], -1)

def even(im, amount, s):
    """Takes out large patches of light and dark, which would show as a repeating pattern."""
    low = blur(im, s); return np.clip(im * (1 - amount + amount * low.mean((0, 1)) / np.maximum(low, 0.02)), 0, 1)

def finish(name, c, depth=4, rough=0.9, gloss=0.0, size=1024, small=512, wrap=True, invert=False, fine=0.5, quality=86):
    lum = c @ np.array([0.3, 0.59, 0.11], np.float32)
    # Photographs in flat light: what is darker is mostly deeper. Broad shading is left out.
    h = sum(w * np.clip((blur(lum, a, wrap) - blur(lum, b, wrap)) * 3.2, -1, 1) for a, b, w in ((0.6, 4, fine), (2, 14, 0.8), (6, 50, 0.7)))
    if invert: h = -h
    h = np.clip(0.5 + h * 0.5, 0, 1)
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * depth; dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * depth
    l = np.sqrt(dx * dx + dy * dy + 1)
    shade = np.clip(1 - np.clip(blur(h, 7, wrap) - h, 0, 1) * 2.2, 0, 1)
    r = np.clip(rough - gloss * (lum - lum.mean()) + 0.12 * (0.5 - h), 0.05, 1)
    save(name, np.dstack([np.clip(c, 0, 1), h]), np.dstack([-dx / l / 2 + 0.5, -dy / l / 2 + 0.5, r, shade]), small, quality)

def save(name, c, n, small, quality=86):
    Image.fromarray((c * 255).astype(np.uint8), "RGBA").save(f"{OUT}/{name}_c.webp", quality=quality, alpha_quality=75, exact=True, method=6)
    im = Image.fromarray((n * 255).astype(np.uint8), "RGBA"); w, hgt = im.size
    im.resize((small * w // max(w, hgt), small * hgt // max(w, hgt)), Image.LANCZOS).save(f"{OUT}/{name}_n.webp", quality=92, alpha_quality=80, exact=True, method=6)

def surface(name, source, depth=4, rough=0.9, gloss=0.0, flat=0.7, grey=0.0, crop=None, bright=None, **more):
    c = load(source, crop=crop)
    c = even(c, flat, max(c.shape) / 14)
    c = resize(tile(c), 1024, 1024)
    if grey: c = c * (1 - grey) + (c @ np.array([0.3, 0.59, 0.11], np.float32))[..., None] * grey
    if bright: c = np.clip(c * bright / c.mean(), 0, 1)
    finish(name, c, depth, rough, gloss, **more)

JOBS = [
    ("stucco", "rendered_cement1", dict(depth=3.5, rough=0.92, grey=0.75, bright=0.74, flat=0.9)),
    ("cement", "wall_concrete_dirty3", dict(depth=3, rough=0.93, grey=0.35, bright=0.56, flat=0.75, crop=(0, 0.03, 1, 0.93))),
    ("block", "wall_breezeblock2", dict(depth=6, rough=0.95, grey=0.3, bright=0.52, flat=0.6)),
    ("oldbrick", "wall_brick_old6", dict(depth=6, rough=0.93, bright=0.45, grey=0.15, flat=0.6)),
    ("stone", "wall_brick_cream_dirty", dict(depth=7, rough=0.92, bright=0.55, flat=0.5)),
    ("slab", "concrete_detail", dict(depth=4, rough=0.9, grey=0.4, bright=0.55, flat=0.8)),
    ("asphalt", "road_tarmac5", dict(depth=5, rough=0.88, grey=0.7, bright=0.3, flat=0.9)),
    ("cobble", "ground_tiled_stones1", dict(depth=8, rough=0.82, grey=0.35, bright=0.45, flat=0.7)),
    ("flags", "ground_slate", dict(depth=7, rough=0.84, grey=0.3, bright=0.5, flat=0.7)),
    ("sand", "ground_mud", dict(depth=4, rough=0.96, grey=0.5, bright=0.6, flat=0.95)),
    ("gravel", "ground_sand_stones", dict(depth=7, rough=0.94, grey=0.2, bright=0.52, flat=0.8)),
    ("rubble", "ground_stones2", dict(depth=9, rough=0.93, grey=0.5, bright=0.48, flat=0.8)),
    ("scrap", "scrap1", dict(depth=7, rough=0.8, grey=0.3, flat=0.7)),
    ("tiles", "floor_tiles_dirty1", dict(depth=3, rough=0.55, flat=0.2, grey=0.2)),
    ("boards", "wood_planks2", dict(depth=5, rough=0.82, grey=0.35, bright=0.5, flat=0.7)),
    ("flaky", "wood_flakey_paint", dict(depth=5, rough=0.72, flat=0.6, bright=0.5)),
    ("crate", "wood_overlapping_plank5" if "wood_overlapping_plank5.png" in FILES else "wood_planks_fence", dict(depth=5, rough=0.8, grey=0.3, bright=0.5, flat=0.6)),
    ("rust", "metal_plate_rusted2", dict(depth=3, rough=0.85, flat=0.7, crop=(0.3, 0.02, 0.62, 0.2), bright=0.36)),
    ("paintmetal", "metal_panels_studded", dict(depth=2, rough=0.45, grey=0.9, bright=0.72, flat=0.9, crop=(0.03, 0.05, 0.46, 0.95))),
    ("corrugated", "metal_corrugated21", dict(depth=7, rough=0.68, flat=0.5, fine=0.3)),
    ("rollshutter", "metal_corrugated16", dict(depth=6, rough=0.55, grey=0.6, bright=0.62, flat=0.4, fine=0.3)),
    ("reed", "fence_cane_square", dict(depth=7, rough=0.85, grey=0.2, bright=0.5, flat=0.6)),
    ("trash", "waste_paper_stack2", dict(depth=6, rough=0.8, flat=0.6, grey=0.15)),
    ("bark", "bark_gnarly2", dict(depth=8, rough=0.94, grey=0.5, bright=0.4, flat=0.7)),
]

# Whole things seen from the front, packed into one sheet: where each goes, in units of 512 (x, y, wide, high).
SHEET = [
    ("door_metal_porthole", 0, 0, 1, 2), ("door_metal_rust_nohandle", 1, 0, 1, 2), ("door_pine", 2, 0, 1, 2), ("door_steel_blue", 3, 0, 1, 2),
    ("door_steel_blue2", 4, 0, 1, 2), ("door_steel_heavy_rust", 5, 0, 1, 2), ("door_steel_heavyduty", 6, 0, 1, 2), ("door_large_old_steel", 7, 0, 1, 2),
    ("door_garage4", 0, 2, 2, 2), ("door_garage3", 2, 2, 2, 2), ("doors_garage6", 4, 2, 2, 2), ("doors_metal_plated", 6, 2, 2, 2),
    ("doors_metal_flaky", 0, 4, 1, 2), ("vents_wood1", 1, 4, 2, 1), ("vents_wood2", 1, 5, 2, 1), ("grill_rusty.", 3, 4, 1, 2), ("vent_fan12", 4, 4, 1, 1), ("sewercover2", 5, 4, 1, 1),
    ("grill_rusty2", 4, 5, 1, 1), ("sewer_grill", 5, 5, 1, 1), ("doors_rough_stone", 6, 4, 2, 2),
]

def sheet(_=None):
    c = np.zeros((6 * 384, 8 * 384, 3), np.float32); u = 384
    for name, x, y, w, h in SHEET:
        file = next(f for f in sorted(FILES) if (f.startswith(name) if not name.endswith(".") else f == name + "png") and f.endswith("png"))
        im = load(file[:-4], (w * u, h * u))
        if name.startswith("sewercover"): im[int(0.44 * h * u):int(0.56 * h * u), int(0.3 * w * u):int(0.7 * w * u)] = np.roll(im, int(0.2 * h * u), 0)[int(0.44 * h * u):int(0.56 * h * u), int(0.3 * w * u):int(0.7 * w * u)]
        grey = (im @ np.array([0.3, 0.59, 0.11], np.float32))[..., None]
        im = im * 0.8 + grey * 0.2
        c[y * u:(y + h) * u, x * u:(x + w) * u] = im
    finish("fronts", c, 4, 0.7, size=3072, small=1536, wrap=False, quality=84)

def grime(_=None):
    """Masks: red, streaks running down from above; green, large patches; blue, pocks where rounds have struck; alpha, fine dirt."""
    n = 1024; rng = np.random.default_rng(3)
    l = np.array([0.3, 0.59, 0.11], np.float32)
    s = resize(tile(load("rendered_stained2"), 0.12), n, n) @ l
    streak = np.clip((s.max() * 0.93 - s) / 0.42, 0, 1)
    p = resize(tile(even(load("wall_concrete_dirty4", crop=(0, 0.06, 1, 1)), 0.5, 200), 0.15), n, n) @ l
    patch = np.clip((blur(p, 3) - p.mean()) / (p.std() * 4) + 0.5, 0, 1)
    pock = np.full((n, n), 0.5, np.float32); yy, xx = np.mgrid[0:n, 0:n]
    for cx, cy, k, spread in ((260, 300, 26, 90), (700, 240, 12, 130), (620, 760, 34, 110), (180, 820, 9, 60)):
        for _ in range(k):
            x, y, r = cx + rng.normal(0, spread), cy + rng.normal(0, spread * 0.7), rng.uniform(5, 15)
            d = np.hypot((xx - x + n / 2) % n - n / 2, (yy - y + n / 2) % n - n / 2) / r * (1 + 0.25 * np.sin(np.arctan2(yy - y, xx - x) * 5 + x))
            pock = np.minimum(pock, np.where(d < 1, 0.5 * d ** 2, 0.5)); pock = np.maximum(pock, np.where((d > 1) & (d < 1.6), 0.5 + 0.35 * (1.6 - d), 0))
    f = resize(tile(load("wall_concrete_dirty2", crop=(0, 0.05, 1, 0.85)), 0.15), n, n) @ l
    fine = np.clip((f - blur(f, 30)) / 0.25 + 0.5, 0, 1)
    Image.fromarray((np.dstack([streak, patch, pock, fine]) * 255).astype(np.uint8), "RGBA").save(f"{OUT}/grime.webp", quality=90, alpha_quality=85, exact=True, method=6)

def signs(_=None):
    """Painted boards with made-up names, worn by sun and sand. Eight rows, one sign each."""
    w, h, rows = 1024, 160, 8; rng = np.random.default_rng(9)
    names = [("HOTEL MIRADA", "8f3b2c", "ecdcb4"), ("PETROL  24 H", "2f5f6f", "efe2bd"), ("TEA & COFFEE", "e4d3a4", "7a3324"), ("TYRES  REPAIRS", "c89a3a", "2d2a26"),
             ("SPICE HOUSE", "4f6b46", "efe2bd"), ("CARPETS", "70334a", "ecd9a6"), ("CINEMA ORIENT", "24405a", "e9c96a"), ("PHARMACY", "d8d6c6", "2f6e58")]
    font = next(f for f in ("/usr/share/fonts/truetype/dejavu/DejaVuSansCondensed-Bold.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf") if os.path.exists(f))
    im = Image.new("RGB", (w, h * rows)); d = ImageDraw.Draw(im)
    for i, (text, back, ink) in enumerate(names):
        d.rectangle([0, i * h, w, (i + 1) * h], fill="#" + back); d.rectangle([10, i * h + 10, w - 11, (i + 1) * h - 11], outline="#" + ink, width=4)
        f = ImageFont.truetype(font, 104); b = d.textbbox((0, 0), text, font=f)
        if b[2] - b[0] > w - 80: f = ImageFont.truetype(font, int(104 * (w - 80) / (b[2] - b[0]))); b = d.textbbox((0, 0), text, font=f)
        d.text(((w - b[2] - b[0]) / 2, i * h + (h - b[3] - b[1]) / 2), text, font=f, fill="#" + ink)
    c = np.asarray(im).astype(np.float32) / 255
    flake = load("metal_rust_flaky_paint", (w, h * rows)) if "metal_rust_flaky_paint.png" in FILES else load("wood_flakey_paint", (w, h * rows))
    l = flake @ np.array([0.3, 0.59, 0.11], np.float32); g = load("wall_concrete_dirty4", (w, h * rows)) @ np.array([0.3, 0.59, 0.11], np.float32)
    bare = np.clip((g.mean() - 1.1 * g.std() - g) / 0.03, 0, 1)[..., None]
    c = c * 0.82 + 0.13 * np.array([0.75, 0.66, 0.5]); c = c * (0.75 + 0.5 * (g[..., None] / g.mean() - 0.5) * 0.8)
    c = c * (1 - bare) + np.array([0.33, 0.24, 0.17]) * (0.6 + l[..., None]) * bare
    finish("signs", np.clip(c, 0, 1).astype(np.float32), 2, 0.8, small=768, wrap=False)

def run(job):
    if callable(job): job()
    else: surface(job[0], job[1], **job[2])
    return job[0] if isinstance(job, tuple) else job.__name__

if __name__ == "__main__":
    only = sys.argv[3].split(",") if len(sys.argv) > 3 else None
    jobs = [j for j in [sheet, grime, signs] + JOBS if not only or (j[0] if isinstance(j, tuple) else j.__name__) in only]
    with ProcessPoolExecutor() as pool:
        for done in pool.map(run, jobs): print(done)
