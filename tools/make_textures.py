"""Draws every surface texture from noise, so all art in the game is our own. Needs numpy, scipy and pillow.
Usage: python tools/make_textures.py game/look
Each surface becomes NAME_c.webp (color, with height in alpha) and NAME_n.webp (normal x, normal y, roughness, shade). All tile."""
import sys
import numpy as np
from concurrent.futures import ProcessPoolExecutor
from PIL import Image
from scipy.ndimage import gaussian_filter
from scipy.spatial import cKDTree

N = 1024
Y, X = np.mgrid[0:N, 0:N] / N

def noise(rng, low, high, slope=1.0, stretch=(1, 1)):
    """Tiling noise between two frequencies, 0 to 1."""
    f = np.fft.fft2(rng.standard_normal((N, N)))
    fy, fx = np.meshgrid(np.fft.fftfreq(N, 1 / N) * stretch[1], np.fft.fftfreq(N, 1 / N) * stretch[0], indexing="ij")
    r = np.hypot(fx, fy) + 1e-6
    f *= r ** -slope * (r >= low) * np.exp(-(r / high) ** 2)
    v = np.fft.ifft2(f).real
    return np.clip(v / (v.std() * 5) + 0.5, 0, 1)

def step(v, a, b):
    t = np.clip((v - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)

def blur(v, s): return gaussian_filter(v, s, mode="wrap")

def cells(rng, count):
    """Distance to the nearest and second nearest scattered points, and which is nearest."""
    p = rng.random((count, 2))
    d, i = cKDTree(p, boxsize=1).query(np.stack([X, Y], -1).reshape(-1, 2), k=2)
    s = np.sqrt(count)
    return d[:, 0].reshape(N, N) * s, d[:, 1].reshape(N, N) * s, i[:, 0].reshape(N, N)

def mix(a, b, t): return np.asarray(a) * (1 - t[..., None]) + np.asarray(b) * t[..., None]
def rgb(h): return np.array([int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)])

def save(out, name, color, height, rough, depth):
    dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * depth
    dy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) * depth
    l = np.sqrt(dx * dx + dy * dy + 1)
    shade = np.clip(1 - np.clip(blur(height, 6) - height, 0, 1) * 3, 0, 1)
    c = np.dstack([np.clip(color, 0, 1), np.clip(height, 0, 1)])
    n = np.dstack([-dx / l / 2 + 0.5, -dy / l / 2 + 0.5, np.clip(rough, 0, 1), shade])
    Image.fromarray((c * 255).astype(np.uint8), "RGBA").save(f"{out}/{name}_c.webp", quality=82, alpha_quality=70, exact=True)
    Image.fromarray((n * 255).astype(np.uint8), "RGBA").resize((512, 512), Image.LANCZOS).save(f"{out}/{name}_n.webp", lossless=True, exact=True)

def bricks(rng, rows, cols, gap, shift=0.5, wobble=0.004):
    wx, wy = (noise(rng, 2, 24) - 0.5) * wobble, (noise(rng, 2, 24) - 0.5) * wobble
    v = (Y + wy) % 1 * rows
    row = np.floor(v).astype(int) % rows
    u = ((X + wx) % 1 * cols + row * shift) % cols
    col = np.floor(u).astype(int) % cols
    fu, fv = u % 1, v % 1
    edge = np.minimum(np.minimum(fu, 1 - fu) * rows / cols, np.minimum(fv, 1 - fv))
    return step(edge, gap * 0.5, gap * 1.6), rng.random((rows, cols))[row, col], rng.random((rows, cols))[row, col]

def plaster(out):
    r = np.random.default_rng(1)
    big, mid, fine = noise(r, 1, 8, 1.2), noise(r, 6, 60, 1.2), noise(r, 60, 400, 0.6)
    a, b, _ = cells(r, 26)
    crack = (1 - step(b - a + (mid - 0.5) * 0.12, 0.0, 0.007)) * step(noise(r, 1, 5, 1), 0.58, 0.72)
    pits = step(noise(r, 30, 160, 0.9), 0.9, 0.95)
    h = 0.6 + (mid - 0.5) * 0.35 + (fine - 0.5) * 0.12 - crack * 0.35 - pits * 0.2
    c = mix(rgb("e9e4da"), rgb("cfc4b2"), step(big, 0.35, 0.75)) * (0.93 + 0.14 * fine[..., None])
    c = mix(c, c * 0.55, np.clip(crack * 0.8 + pits * 0.35, 0, 1))
    save(out, "plaster", c, h, 0.86 + 0.1 * (fine - 0.5), 5)

def brick(out):
    r = np.random.default_rng(2)
    f, t1, t2 = bricks(r, 16, 6, 0.07)
    fine, mid = noise(r, 60, 400, 0.6), noise(r, 6, 60, 1.1)
    c = mix(mix(rgb("a5714f"), rgb("8a5238"), t1), rgb("c09a72"), step(t2, 0.6, 1) * 0.7) * (0.8 + 0.4 * mid[..., None])
    c = mix(rgb("b5a68f") * (0.85 + 0.3 * fine[..., None]), c, f)
    save(out, "brick", c, 0.2 + f * (0.5 + 0.12 * t2) + (mid - 0.5) * 0.3 + (fine - 0.5) * 0.1, 0.92 - 0.05 * f, 7)

def concrete(out):
    r = np.random.default_rng(3)
    big, mid, fine = noise(r, 1, 7, 1.1), noise(r, 5, 60, 1.1), noise(r, 80, 420, 0.4)
    pits = step(noise(r, 30, 140, 0.8), 0.83, 0.88)
    streak = noise(r, 2, 60, 0.9, (1, 9))
    c = mix(rgb("b9b5ab"), rgb("918c82"), step(big * 0.6 + streak * 0.4, 0.35, 0.7)) * (0.9 + 0.2 * fine[..., None])
    c = mix(c, c * 0.5, pits * 0.7)
    save(out, "concrete", c, 0.6 + (mid - 0.5) * 0.25 + (fine - 0.5) * 0.12 - pits * 0.3, 0.88 - 0.1 * (big - 0.5), 5)

def planks(out):
    r = np.random.default_rng(4)
    n = 7
    k = np.floor(X * n).astype(int) % n
    fx = X * n % 1
    seam = step(np.minimum(fx, 1 - fx), 0.012, 0.045)
    shift = r.integers(0, N, n)[k]
    grain = noise(r, 3, 260, 0.75, (0.35, 7))
    rows = (np.arange(N)[:, None] + shift) % N
    grain = grain[rows, np.arange(N)[None, :]]
    fine = noise(r, 60, 400, 0.4, (0.4, 6))
    tone = r.random(n)[k]
    c = mix(rgb("a98a62"), rgb("6d5236"), step(grain, 0.2, 0.9)) * (0.78 + 0.4 * tone[..., None]) * (0.9 + 0.2 * fine[..., None])
    nail = np.zeros((N, N))
    for y in (0.04, 0.54):
        nail = np.maximum(nail, 1 - step(np.hypot((np.minimum(abs(fx - 0.25), abs(fx - 0.75))) / n, Y - y), 0.002, 0.0042))
    c = mix(c * (0.3 + 0.7 * seam[..., None]), rgb("3a332d"), nail)
    save(out, "planks", c, 0.15 + seam * 0.55 + (grain - 0.5) * 0.3 + 0.08 * tone, 0.78 + 0.15 * grain, 5)

def dirt(out):
    r = np.random.default_rng(5)
    big, mid, fine = noise(r, 1, 8, 1.1), noise(r, 5, 80, 1.0), noise(r, 80, 480, 0.3)
    c = mix(rgb("b9a17d"), rgb("957c5b"), step(big * 0.5 + mid * 0.5, 0.35, 0.68)) * (0.86 + 0.28 * fine[..., None])
    h = 0.35 + (mid - 0.5) * 0.4 + (fine - 0.5) * 0.12
    for count, size, tall in ((160, 0.24, 0.3), (1500, 0.3, 0.18), (5000, 0.32, 0.1)):
        a, _, i = cells(r, count)
        keep, tone = r.random(count)[i], r.random(count)[i]
        s = (1 - step(a, size * 0.55, size)) * (keep > 0.55)
        c = mix(c, mix(rgb("a89c88"), rgb("7d705f"), tone) * (0.85 + 0.3 * fine[..., None]), s)
        h = h + s * tall * (0.6 + 0.4 * tone)
    save(out, "dirt", c, h, 0.93 - 0.06 * mid, 5)

def paving(out):
    r = np.random.default_rng(6)
    f, t1, t2 = bricks(r, 5, 4, 0.03, 0.5, 0.012)
    big, mid, fine = noise(r, 1, 8, 1.1), noise(r, 6, 80, 1.0), noise(r, 80, 480, 0.3)
    f *= 1 - step(noise(r, 3, 30, 1.0), 0.66, 0.76) * 0.8
    c = mix(rgb("a69c8b"), rgb("857a69"), t1) * (0.75 + 0.3 * mid[..., None] + 0.2 * fine[..., None])
    dust = np.clip(1 - f + step(big, 0.45, 0.75) * 0.6, 0, 1)
    c = mix(c, rgb("b39a75") * (0.8 + 0.3 * fine[..., None]), dust * 0.85)
    save(out, "paving", c, 0.3 + f * (0.35 + 0.1 * t2) + (mid - 0.5) * 0.25 + (fine - 0.5) * 0.12, 0.72 + 0.2 * dust, 5)

def cloth(out):
    r = np.random.default_rng(7)
    k = 128
    warp, weft = np.sin(X * np.pi * 2 * k), np.sin(Y * np.pi * 2 * k)
    over = np.sin(X * np.pi * k) * np.sin(Y * np.pi * k) > 0
    w = np.where(over, abs(np.sin(X * np.pi * k)), abs(np.sin(Y * np.pi * k)))
    mid, fine = noise(r, 3, 50, 1.0), noise(r, 60, 400, 0.4)
    c = np.ones((N, N, 3)) * (0.62 + 0.18 * w + 0.22 * (mid - 0.5) + 0.12 * (fine - 0.5))[..., None]
    save(out, "cloth", c, 0.4 + 0.18 * w + (mid - 0.5) * 0.5, 0.95 + 0 * w, 3.5)

def metal(out):
    r = np.random.default_rng(8)
    big, mid, fine = noise(r, 1, 10, 1.1), noise(r, 6, 90, 0.9), noise(r, 80, 480, 0.3)
    rust = step(mid * 0.6 + big * 0.4, 0.68, 0.74)
    scratch = step(noise(r, 8, 500, 0.3, (0.12, 3)), 0.78, 0.86)
    c = np.ones((N, N, 3)) * (0.86 + 0.14 * (big - 0.5) + 0.06 * (fine - 0.5))[..., None]
    c = mix(c, [1, 1, 1], scratch * 0.3)
    c = mix(c, mix(rgb("7a4526"), rgb("4a2a1a"), fine), rust * 0.9)
    save(out, "metal", c, 0.6 + (fine - 0.5) * 0.05 - rust * 0.12 * (0.5 + mid), 0.45 + 0.45 * rust + 0.12 * (mid - 0.5), 4)

def blend(out):
    """Four plain noises that decide where one surface gives way to another."""
    r = np.random.default_rng(9)
    v = np.dstack([noise(r, 1, 40, 1.35), noise(r, 2, 90, 1.1), noise(r, 1, 6, 1), noise(r, 3, 200, 0.9, (6, 0.6))])
    Image.fromarray((v * 255).astype(np.uint8), "RGBA").save(f"{out}/blend.webp", quality=82, alpha_quality=70, exact=True)

def sprites(out):
    """Four ragged puffs of smoke on one sheet, a muzzle flash, and a chipped bullet hole."""
    r = np.random.default_rng(10)
    big, small = noise(r, 2, 40, 1.25), noise(r, 8, 200, 1.1)
    u, v = (X * 2 % 1) * 2 - 1, (Y * 2 % 1) * 2 - 1
    d = np.hypot(u, v)
    body = step(1 - d + (big - 0.5) * 0.9 + (small - 0.5) * 0.3, 0.12, 0.75) * step(1 - d, 0.0, 0.18)
    light = np.clip(0.8 - v * 0.14 + (big - 0.5) * 0.55 + (small - 0.5) * 0.35, 0, 1)
    c = np.dstack([light, light, light, body])
    Image.fromarray((c * 255).astype(np.uint8), "RGBA").resize((512, 512), Image.LANCZOS).save(f"{out}/puff.webp", quality=82, alpha_quality=70, exact=True)
    x, y = X * 2 - 1, Y * 2 - 1
    d, a = np.hypot(x, y), np.arctan2(y, x)
    rays = np.clip(0.34 + 0.5 * np.abs(np.cos(a * 2.5 + 0.4)) ** 5 + (big - 0.5) * 0.5, 0.05, 1)
    core = np.clip(1 - d / rays, 0, 1)
    f = np.dstack([np.ones_like(d), np.clip(0.42 + core * 0.8, 0, 1), np.clip(core * 1.3 - 0.2, 0, 1), np.clip(core * 2.4, 0, 1)])
    Image.fromarray((f * 255).astype(np.uint8), "RGBA").resize((256, 256), Image.LANCZOS).save(f"{out}/flash.webp", quality=82, alpha_quality=70, exact=True)
    edge = 0.52 + (small - 0.5) * 0.9 + 0.1 * np.sin(a * 5)
    chip, hole = 1 - step(d, edge - 0.04, edge + 0.04), 1 - step(d, 0.2, 0.27)
    tone = np.clip(0.78 + (small - 0.5) * 0.5 - 0.3 * step(d, edge - 0.2, edge), 0, 1) * (1 - hole * 0.93)
    h = np.dstack([tone, tone * 0.96, tone * 0.9, chip])
    Image.fromarray((h * 255).astype(np.uint8), "RGBA").resize((128, 128), Image.LANCZOS).save(f"{out}/hole.webp", quality=82, alpha_quality=70, exact=True)

if __name__ == "__main__":
    with ProcessPoolExecutor() as pool:
        for job in [pool.submit(f, sys.argv[1]) for f in (plaster, brick, concrete, planks, dirt, paving, cloth, metal, blend, sprites)]:
            job.result()
