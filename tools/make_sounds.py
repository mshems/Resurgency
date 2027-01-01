#!/usr/bin/env python3
"""Makes every sound in game/sounds from scratch. Nothing here is recorded or copied from another game.

Needs numpy and scipy, plus ffmpeg for the wind loop:  python3 tools/make_sounds.py [name ...]
Files are called name_1.wav, name_2.wav and so on; the game picks one at random each time.
To use a real recording instead, save it over one of these files. Keep its name, mono, and any sample rate.
"""
import os, subprocess, sys, tempfile, wave, zlib
import numpy as np
from scipy.signal import butter, sosfilt, fftconvolve

RATE = 44100
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "game", "sounds")
rng = np.random.default_rng(1)


# ---- Building blocks ----

def time(seconds): return np.arange(int(seconds * RATE)) / RATE
def noise(seconds): return rng.standard_normal(int(seconds * RATE))
def between(a, b): return rng.uniform(a, b)

def band(x, low=None, high=None, order=2):
    if low and high: sos = butter(order, [low, min(high, RATE * 0.49)], "band", fs=RATE, output="sos")
    elif low: sos = butter(order, low, "high", fs=RATE, output="sos")
    else: sos = butter(order, min(high, RATE * 0.49), "low", fs=RATE, output="sos")
    return sosfilt(sos, x)

def unit(x): return x / (np.max(np.abs(x)) + 1e-9)
def level(x): return x / (np.sqrt(np.mean(x ** 2)) + 1e-9)

def env(t, attack, decay, curve=1.0):
    """Rises over attack seconds, then falls to 1/e in decay seconds. A curve below 1 has a longer tail."""
    return np.clip(t / max(attack, 1e-5), 0, 1) * np.exp(-np.power(np.maximum(t - attack, 0) / decay, curve))

def puff(seconds, low, high, attack, decay, curve=1.0):
    """A burst of noise in one band."""
    n = int(seconds * RATE)
    return level(band(noise(seconds + 0.06), low, high)[-n:]) * env(time(seconds), attack, decay, curve)

def drop(seconds, start, end, fall, decay, attack=0.001):
    """A tone that slides down in pitch: the thump under a shot or a step."""
    t = time(seconds)
    return np.sin(2 * np.pi * np.cumsum(end + (start - end) * np.exp(-t / fall)) / RATE) * env(t, attack, decay)

def ring(seconds, modes, spread=0.02):
    """Something struck: a sum of fading tones. Each mode is (frequency, loudness, fade time)."""
    t = time(seconds)
    out = np.zeros(len(t))
    for f, a, d in modes:
        f *= between(1 - spread, 1 + spread)
        out += a * between(0.7, 1.3) * np.sin(2 * np.pi * f * t + between(0, 6.28)) * env(t, 0.0002, d)
    return out

def grains(seconds, count, low, high, fall, size=0.004, first=0.0):
    """Falling grit: many tiny clicks, crowded at the start."""
    out = np.zeros(int(seconds * RATE))
    for _ in range(count):
        at = int((first + rng.exponential(fall)) * RATE)
        n = int(between(0.4, 1.6) * size * RATE)
        if at + n >= len(out): continue
        f = between(low, high)
        t = np.arange(n) / RATE
        out[at:at + n] += rng.exponential(0.5) * np.sin(2 * np.pi * f * t + between(0, 6.28)) * np.exp(-t / (size * 0.25)) * np.clip(t * 8000, 0, 1)
    return out

def place(total, *parts):
    """Lays sounds on one timeline: (start seconds, loudness, sound)."""
    out = np.zeros(int(total * RATE))
    for at, gain, x in parts:
        i = int(at * RATE)
        x = x[:max(0, len(out) - i)]
        out[i:i + len(x)] += x * gain
    return out

def squash(x, drive): return np.tanh(x * drive) / np.tanh(drive)

def fade(x, out=0.02):
    n = min(int(out * RATE), len(x))
    x = x.copy()
    x[-n:] *= np.linspace(1, 0, n) ** 2
    return x


# ---- Guns ----

def pressure(length_ms):
    """The pressure wave of a muzzle blast: straight up, then down through zero into a shallow dip."""
    t = time(0.02)
    t0 = length_ms / 1000
    return (1 - t / t0) * np.exp(-t / t0)

GUNS = {
    #               blast ms, thump from/to Hz, thump s, low, mid, high amounts, mid centre, body s, drive
    "light_rifle": dict(ms=0.45, thump=(190, 62), hold=0.040, low=0.62, mid=1.15, high=1.70, centre=2000, body=0.046, drive=2.6),
    "heavy_rifle": dict(ms=0.75, thump=(150, 46), hold=0.065, low=0.85, mid=1.15, high=1.45, centre=1500, body=0.062, drive=2.9),
    "pistol":      dict(ms=0.38, thump=(230, 95), hold=0.026, low=0.50, mid=1.05, high=1.20, centre=1600, body=0.032, drive=2.3),
    "shotgun":     dict(ms=1.10, thump=(135, 48), hold=0.070, low=1.05, mid=1.25, high=1.10, centre=950, body=0.074, drive=3.2),
}

def blast(g, seconds=0.5):
    """The shot itself, near the muzzle, with the first bounces off the ground."""
    c = g["centre"] * between(0.93, 1.07)
    x = place(seconds,
        (0, 2.6, pressure(g["ms"] * between(0.9, 1.1))),
        (0.0004, 1.5 * g["low"], drop(seconds, *g["thump"], 0.018, g["hold"])),
        (0.0003, 0.62 * g["low"], puff(seconds, 90, 420, 0.0008, g["body"] * 1.5)),
        (0.0002, 0.60 * g["mid"], puff(seconds, c * 0.45, c * 2.1, 0.0004, g["body"])),
        (0.0001, 0.34 * g["high"], puff(seconds, 3200, 13000, 0.0002, g["body"] * 0.42)),
        # Gas still rushing out after the crack.
        (0.006, 0.13 * g["mid"], puff(seconds - 0.01, 500, 5000, 0.004, g["body"] * 2.2)))
    # Overloading gives it weight; the fall afterwards keeps shots in a burst apart.
    direct = squash(x, g["drive"]) * env(time(seconds), 0, g["body"] * 2.4, 0.9)
    # Ground and near walls answer within a few hundredths of a second, each time duller.
    out = direct.copy()
    for ms, gain, cut in ((between(3, 5), 0.38, 6000), (between(11, 17), 0.22, 3200), (between(24, 36), 0.16, 2000), (between(48, 70), 0.10, 1300)):
        n = int(ms / 1000 * RATE)
        out[n:] += band(direct, high=cut)[:-n] * gain
    return band(out, 32)

def action(heavy=1.0):
    """The bolt running back and forward, as the shooter hears it."""
    back = ring(0.08, [(1450 / heavy, 0.5, 0.010), (2900 / heavy, 0.6, 0.008), (4700, 0.4, 0.006), (7300, 0.25, 0.004)]) + 0.35 * puff(0.08, 2000, 9000, 0.0005, 0.007)
    return place(0.2, (0.016, 0.7, back), (0.052, 1.0, back[::1] * 0.9), (0.056, 0.4, drop(0.1, 260, 140, 0.01, 0.018)))

def gun(name, own):
    g = GUNS[name]
    x = unit(blast(g))
    if own: x = place(0.55, (0, 1, x), (0, 0.20, unit(action(1.25 if name in ("heavy_rifle", "shotgun") else 1.0))), (0, 0.35, drop(0.3, g["thump"][0] * 0.7, g["thump"][1] * 0.8, 0.02, g["hold"] * 1.3)))
    return fade(squash(unit(x), 1.5), 0.1)

def far_gun(name):
    """The same shot from a few hundred metres: the snap is gone, the boom rolls."""
    g = GUNS[name]
    x = unit(blast(g, 0.6))
    ir = np.zeros(int(1.3 * RATE))
    ir[0] = 1
    for _ in range(26):
        at = between(0.012, 0.75)
        ir[int(at * RATE)] += between(-1, 1) * 0.45 * np.exp(-at / 0.20)
    t = time(1.3)
    ir += 0.020 * noise(1.3) * np.exp(-t / 0.26) * np.clip(t / 0.02, 0, 1)
    y = fftconvolve(x, ir)[:int(1.5 * RATE)]
    y = 0.75 * band(y, 45, 900) + 0.4 * band(y, 300, 2400)
    return fade(squash(unit(y), 1.6), 0.4)

def quiet_gun(name):
    """With a suppressor: a cough of gas, and the action is suddenly the loudest part."""
    small, big = name == "pistol", 1.5 if name == "heavy_rifle" else 1
    x = place(0.4,
        (0, 0.55, puff(0.4, 180 / big, 1100 / big, 0.0015, 0.020 if small else 0.028 * big)),
        (0.0005, 0.30, puff(0.4, 1200, 5200, 0.001, 0.013 if small else 0.018)),
        (0, 0.8 * big, drop(0.3, 210 if small else 170 / big, 85 if small else 70 / big, 0.012, 0.022 if small else 0.034 * big)),
        (0.004, 0.10, puff(0.35, 2500, 9000, 0.004, 0.045)),
        (0.004, 0.42, unit(action(0.85 if small else 1.0))))
    return fade(squash(unit(x), 1.8), 0.08)


# ---- What the surroundings add after a shot ----

def tail(kind):
    seconds, fade_low, fade_high, dense, gain = {"open": (2.4, 0.55, 0.18, 0.25, 0.7), "street": (1.9, 0.42, 0.20, 0.09, 1.0), "room": (0.9, 0.15, 0.11, 0.008, 1.0)}[kind]
    t = time(seconds)
    ir = np.zeros(len(t))
    # Separate echoes first: distant buildings in the open, both sides of the street, or the walls of a room.
    if kind == "street":
        gap = between(0.036, 0.048)
        taps = [(gap * k * between(0.97, 1.03), 0.75 ** k) for k in range(1, 12)] + [(between(0.02, 0.5), between(0.1, 0.4)) for _ in range(16)]
    elif kind == "open": taps = [(between(0.14, 0.9), between(0.15, 0.6)) for _ in range(13)]
    else: taps = [(between(0.004, 0.05), between(0.3, 0.9)) for _ in range(18)]
    for at, g in taps: ir[int(at * RATE)] += g * (1 if rng.random() < 0.6 else -1) * np.exp(-at / fade_low)
    wash = noise(seconds) * np.clip((t - dense * 0.1) / dense, 0, 1)
    low, high = band(wash, 60, 900) * np.exp(-t / fade_low), band(wash, 900, 6000) * np.exp(-t / fade_high)
    ir = band(ir, high=7000 if kind != "open" else 3500) + gain * (0.10 * low + 0.09 * high)
    y = band(fftconvolve(unit(blast(GUNS["light_rifle"])), ir)[:len(t)], 110, order=1)
    if kind != "room": y *= np.clip(t / 0.02, 0.15, 1)
    return fade(squash(unit(band(y, 50)), 1.4), 0.4 if kind != "room" else 0.2)


# ---- Rounds passing and landing ----

def crack():
    """A supersonic round: two pressure jumps a moment apart, and their reflection off the ground."""
    n = int(between(0.16, 0.26) / 1000 * RATE) + 2
    wave_ = np.concatenate([np.linspace(1, -1, n), np.zeros(int(0.16 * RATE) - n)])
    x = place(0.16, (0, 1.5, wave_), (0.0001, 0.30, puff(0.15, 2500, 15000, 0.0001, 0.0045)), (0.0002, 0.16, puff(0.15, 700, 3500, 0.0002, 0.012)))
    for ms, gain in ((between(2.5, 5), 0.5), (between(9, 16), 0.25), (between(22, 40), 0.13)):
        k = int(ms / 1000 * RATE)
        x[k:] += band(x, high=6500)[:-k] * gain
    return fade(squash(unit(x), 2.2))

def whiz():
    """A slow round: air tearing, dropping in pitch as it goes by."""
    t = time(0.30)
    shape = np.exp(-((t - 0.10) / 0.045) ** 2)
    f = 2300 - 1100 / (1 + np.exp(-(t - 0.10) / 0.018))
    tone = np.sin(2 * np.pi * np.cumsum(f * (1 + 0.012 * band(noise(0.30), high=90) * 8)) / RATE)
    return fade(unit((0.5 * level(band(noise(0.30), 900, 5200)) * 0.5 + tone * 0.35) * shape))

def ricochet():
    """A tumbling fragment whirring away."""
    s = between(0.55, 0.9)
    t = time(s)
    f0 = between(2300, 3900)
    f = f0 * (0.42 + 0.58 * np.exp(-t / between(0.22, 0.42)))
    flutter = 1 + 0.55 * np.sin(2 * np.pi * np.cumsum(between(55, 95) * np.exp(-t / 0.8)) / RATE)
    phase = 2 * np.pi * np.cumsum(f) / RATE
    x = (np.sin(phase) + 0.35 * np.sin(2.01 * phase) + 0.25 * level(band(noise(s), 1500, 6000))) * flutter * env(t, 0.012, s * 0.30)
    hit = ring(s, [(3100, 0.8, 0.02), (5200, 0.6, 0.014), (7900, 0.4, 0.01)])
    return fade(unit(x * 0.6 + hit * 0.5 + puff(s, 1500, 9000, 0.0002, 0.006) * 0.5), 0.1)

def impact(kind):
    if kind == "concrete":
        x = place(0.5, (0, 1.0, puff(0.3, 900, 7500, 0.0002, 0.010)), (0, 0.8, drop(0.2, 420, 150, 0.006, 0.014)), (0, 0.5, puff(0.3, 250, 900, 0.0004, 0.022)), (0.01, 0.55, grains(0.45, 55, 1800, 7000, 0.09)))
    elif kind == "plaster":
        x = place(0.45, (0, 0.9, puff(0.3, 500, 3800, 0.0003, 0.014)), (0, 0.8, drop(0.2, 330, 170, 0.008, 0.020)), (0.008, 0.35, grains(0.4, 40, 900, 4200, 0.07)), (0, 0.25, puff(0.4, 1500, 8000, 0.004, 0.05)))
    elif kind == "wood":
        x = place(0.4, (0, 1.0, ring(0.3, [(310, 0.9, 0.030), (520, 0.8, 0.024), (890, 0.7, 0.016), (1480, 0.5, 0.010), (2350, 0.3, 0.006)], 0.12)), (0, 0.55, puff(0.2, 900, 6000, 0.0002, 0.006)), (0.004, 0.40, grains(0.3, 18, 1200, 5000, 0.035, 0.003)))
    elif kind == "sand":
        x = place(0.4, (0, 1.0, puff(0.3, 120, 900, 0.0012, 0.026)), (0, 0.7, drop(0.2, 170, 80, 0.012, 0.028)), (0.004, 0.22, puff(0.35, 2500, 9000, 0.005, 0.045)))
    elif kind == "steel":
        f = between(620, 980)
        x = place(1.1, (0, 1.0, ring(1.1, [(f * m, a, d) for m, a, d in ((1, 0.35, 0.22), (2.32, 0.7, 0.20), (3.85, 0.8, 0.15), (5.13, 0.55, 0.11), (7.4, 0.4, 0.07), (9.7, 0.25, 0.04))], 0.03)), (0, 0.9, puff(0.2, 1500, 11000, 0.0001, 0.004)), (0, 0.6, drop(0.2, 300, 140, 0.01, 0.02)))
    else:  # flesh
        x = place(0.3, (0, 1.0, puff(0.25, 140, 750, 0.001, 0.020)), (0, 0.8, drop(0.2, 190, 75, 0.014, 0.026)), (0.003, 0.30, puff(0.2, 900, 3200, 0.002, 0.012)))
    return fade(squash(unit(x), 1.6), 0.06)


# ---- People ----

def step(kind):
    """Heel, then the ball of the foot, with whatever the ground does under a boot."""
    roll = between(0.055, 0.085)
    def foot(gain):
        if kind == "concrete": return gain * place(0.25, (0, 0.75, drop(0.2, 170, 80, 0.012, 0.018)), (0, 0.70, puff(0.2, 350, 1700, 0.0015, 0.013)), (0.001, 0.13, puff(0.2, 2500, 8000, 0.001, 0.010)), (0.004, 0.18, grains(0.2, 14, 2200, 7000, 0.03, 0.0025)))
        if kind == "wood": return gain * place(0.25, (0, 1.0, ring(0.25, [(98, 1.0, 0.055), (176, 0.8, 0.040), (290, 0.6, 0.026), (510, 0.3, 0.014)], 0.08)), (0, 0.30, puff(0.2, 500, 2500, 0.001, 0.008)))
        if kind == "steel": return gain * place(0.4, (0, 0.8, ring(0.4, [(210, 0.7, 0.10), (437, 0.8, 0.09), (803, 0.6, 0.07), (1390, 0.45, 0.05), (2210, 0.25, 0.03)], 0.05)), (0, 0.5, drop(0.2, 160, 80, 0.012, 0.02)), (0, 0.25, puff(0.2, 1200, 6000, 0.0008, 0.006)))
        return gain * place(0.25, (0, 0.6, drop(0.2, 120, 62, 0.015, 0.026)), (0, 0.75, puff(0.25, 450, 3200, 0.008, 0.030)), (0.004, 0.45, grains(0.25, 60, 1500, 6500, 0.035, 0.002)))
    x = place(0.42, (0, 1, foot(1)), (roll, between(0.4, 0.6), foot(1)), (roll * 0.4, 0.05, level(band(noise(0.12), 1200, 5000)) * np.hanning(int(0.12 * RATE))))
    return fade(squash(unit(x), 1.3), 0.08)

def cloth(seconds=0.28, strength=1.0):
    """Straps, pouches and sleeves."""
    t = time(seconds)
    shape = np.hanning(len(t)) * (0.5 + 0.5 * np.clip(band(noise(seconds), high=30) * 12, -1, 1))
    return fade(unit(level(band(noise(seconds), 700, 5200)) * shape + strength * 0.3 * unit(grains(seconds, 7, 1800, 4200, seconds * 0.4, 0.005)) * np.hanning(len(t))))

def body_fall():
    return fade(squash(unit(place(0.8, (0, 0.6, puff(0.3, 90, 500, 0.004, 0.04)), (0.02, 0.8, drop(0.3, 110, 52, 0.02, 0.05)), (0.16, 1.0, drop(0.3, 95, 45, 0.02, 0.06)), (0.16, 0.6, puff(0.4, 110, 900, 0.003, 0.05)), (0.05, 0.25, cloth(0.5)), (0.27, 0.35, ring(0.3, [(900, 0.6, 0.02), (1750, 0.6, 0.016), (3100, 0.4, 0.01)])))), 1.4), 0.1)

def palm():
    """A gloved hand coming down flat on top of a wall, with the sleeve and sling following it."""
    return fade(squash(unit(place(0.35, (0, 1.0, puff(0.2, 450, 2600, 0.0006, between(0.010, 0.015))), (0, 0.7, drop(0.2, between(210, 260), 110, 0.008, 0.018)), (0.002, 0.12, puff(0.2, 2500, 7000, 0.0008, 0.006)), (0.02, 0.18, cloth(0.25)))), 1.4), 0.08)

def hurt():
    return fade(squash(unit(place(0.4, (0, 1.0, drop(0.3, 170, 58, 0.02, 0.05)), (0, 0.7, puff(0.3, 150, 900, 0.001, 0.024)), (0.002, 0.2, puff(0.3, 1500, 5000, 0.002, 0.012)))), 1.8), 0.1)


# ---- Things in the hands ----

def click(modes, thud=0.0, hiss=0.3, seconds=0.12):
    return ring(seconds, modes, 0.03) + hiss * puff(seconds, 1800, 9000, 0.0002, 0.005) + thud * drop(seconds, 280, 130, 0.008, 0.018)

LATCH = [(1850, 0.6, 0.007), (3400, 0.8, 0.006), (5600, 0.5, 0.005), (8100, 0.3, 0.003)]
RAIL = [(1180, 0.7, 0.014), (2350, 0.8, 0.012), (3900, 0.6, 0.009), (6200, 0.35, 0.006)]

def handling(kind):
    slide = lambda s, lo, hi: level(band(noise(s), lo, hi)) * np.hanning(int(s * RATE)) * 0.25
    x = {
        "dry": lambda: place(0.12, (0, 1, click(LATCH, 0.1))),
        "magout": lambda: place(0.35, (0, 0.8, click(LATCH)), (0.03, 0.9, slide(0.12, 1200, 5000)), (0.06, 0.4, click(RAIL, 0.2)), (0.16, 0.18, cloth(0.18))),
        "magin": lambda: place(0.35, (0, 0.6, slide(0.09, 900, 4500)), (0.075, 1.0, click(RAIL, 1.1, 0.5)), (0.088, 0.5, click(LATCH))),
        "bolt": lambda: place(0.35, (0, 0.5, click(LATCH)), (0.01, 1.0, slide(0.06, 1500, 7000)), (0.065, 1.2, click(RAIL, 0.8, 0.6)), (0.072, 0.4, click(LATCH))),
        "draw": lambda: place(0.45, (0, 0.6, cloth(0.34)), (0.17, 0.35, click(RAIL, 0.4)), (0.26, 0.2, click(LATCH))),
        "raise": lambda: place(0.24, (0, 0.8, cloth(0.2, 0.4)), (0.09, 0.10, click(LATCH))),
        "pin": lambda: place(0.4, (0, 0.5, ring(0.3, [(4300, 0.7, 0.05), (6900, 0.6, 0.04), (9800, 0.3, 0.025)])), (0.03, 0.8, slide(0.05, 3000, 9000)), (0.11, 0.7, click(LATCH, 0.2))),
        "throw": lambda: level(band(noise(0.32), 350, 2600)) * np.hanning(int(0.32 * RATE)) ** 2,
        "clink": lambda: place(0.3, (0, 1, ring(0.3, [(1650, 0.8, 0.030), (2900, 0.7, 0.022), (4700, 0.4, 0.014)], 0.06)), (0, 0.8, drop(0.15, 330, 160, 0.008, 0.016)), (0, 0.4, puff(0.2, 900, 5000, 0.0004, 0.006))),
    }[kind]()
    return fade(squash(unit(x), 1.3))

def casing():
    """An empty case bouncing on hard ground, each bounce quicker and quieter."""
    f = between(3900, 5200)
    parts, at, gap, gain = [], 0.0, between(0.085, 0.13), 1.0
    for _ in range(6):
        parts.append((at, gain, ring(0.12, [(f, 0.8, 0.022), (f * 1.52, 0.7, 0.017), (f * 2.18, 0.4, 0.010)], 0.05) + 0.2 * puff(0.12, 2500, 12000, 0.0001, 0.002)))
        at += gap; gap *= between(0.55, 0.72); gain *= between(0.45, 0.65)
    return fade(unit(place(0.5, *parts)))


# ---- Grenades ----

def explosion(far=False):
    s = 2.8
    body = place(s,
        (0, 3.0, pressure(2.6)),
        (0.001, 1.1, drop(s, 120, 36, 0.05, 0.18)),
        (0.001, 0.8, puff(s, 70, 400, 0.002, 0.20, 0.8)),
        (0.0005, 1.05, puff(s, 350, 2400, 0.001, 0.12, 0.8)),
        (0.0002, 0.75, puff(s, 1800, 11000, 0.0003, 0.045, 0.8)))
    x = squash(body, 3.0)
    ir = np.zeros(int(1.6 * RATE)); ir[0] = 1
    for _ in range(18):
        at = between(0.03, 0.9)
        ir[int(at * RATE)] += between(-0.5, 0.5) * np.exp(-at / 0.35)
    x = fftconvolve(x, band(ir, high=3500) + 0.6 * ir * (np.arange(len(ir)) == 0))[:int(s * RATE)]
    if far: return fade(squash(unit(0.8 * band(x, 45, 420) + 0.4 * band(x, 300, 1600)), 1.7), 0.8)
    dirt = grains(s, 420, 500, 5500, 0.45, 0.005, 0.22)
    return fade(squash(unit(place(s, (0, 1, unit(x)), (0, 0.10, unit(dirt)))), 1.5), 0.8)

def smoke_pop(): return fade(squash(unit(place(0.5, (0, 1, drop(0.3, 260, 90, 0.015, 0.03)), (0, 0.6, puff(0.3, 400, 3000, 0.001, 0.02)), (0.02, 0.4, puff(0.45, 1800, 8000, 0.03, 0.15)))), 1.5), 0.1)

def hiss():
    s = 6.0
    t = time(s)
    return fade(unit(level(band(noise(s), 1600, 8500)) * np.clip(t / 0.15, 0, 1) * np.exp(-t / 2.6) * (1 + 0.25 * np.clip(band(noise(s), high=9) * 25, -1, 1))), 1.0)


# ---- Signals that are not in the world ----

def signal(kind):
    if kind == "hit": return fade(unit(place(0.09, (0, 1, ring(0.09, [(1900, 0.6, 0.010), (3300, 0.4, 0.007)], 0)), (0, 0.5, puff(0.08, 900, 4000, 0.0003, 0.006)))))
    if kind == "blocked": return fade(unit(place(0.2, (0, 1, ring(0.2, [(2600, 0.8, 0.030), (4150, 0.6, 0.022)], 0)), (0, 0.5, puff(0.1, 300, 1400, 0.0005, 0.010)))))
    if kind == "beep": return fade(unit(ring(0.12, [(880, 1.0, 0.045), (1760, 0.2, 0.03)], 0) * np.clip(time(0.12) / 0.003, 0, 1)))
    if kind == "chat": return fade(unit(ring(0.1, [(1320, 0.7, 0.018), (1980, 0.3, 0.012)], 0) * np.clip(time(0.1) / 0.002, 0, 1)))
    if kind == "horn":
        t = time(1.3)
        x = sum(a * np.sin(2 * np.pi * f * t * (1 + 0.0015 * np.sin(2 * np.pi * 5 * t))) for f, a in ((196, 1), (294, 0.7), (392, 0.5), (588, 0.25), (784, 0.12)))
        return fade(squash(unit(x * env(t, 0.03, 0.45)), 1.6), 0.3)
    t = time(5.0)  # ringing ears
    x = 0.7 * np.sin(2 * np.pi * 5870 * t) + 0.5 * np.sin(2 * np.pi * 5893 * t) + 0.3 * np.sin(2 * np.pi * 7410 * t)
    return fade(unit(x * np.clip(t / 0.05, 0, 1) * np.exp(-t / 1.3)), 1.5)

def wind():
    """Twenty seconds of stereo air that joins up with itself."""
    s, over = 20, 3
    def side():
        n = noise(s + over)
        slow = lambda cut: 0.5 + 0.5 * np.clip(unit(band(noise(s + over), high=cut, order=1)) * 1.6, -1, 1)
        x = level(band(n, 70, 320)) * (0.35 + 0.65 * slow(0.25)) + 0.30 * level(band(n, 320, 1100)) * slow(0.35) ** 2
        k = int(over * RATE)
        ramp = np.linspace(0, np.pi / 2, k)
        x[:k] = x[:k] * np.sin(ramp) + x[-k:] * np.cos(ramp)
        return x[:-k]
    a, b, both = side(), side(), side()
    return unit(np.stack([a + 0.6 * both, b + 0.6 * both], 1)) * 0.7


SOUNDS = {}
for g in GUNS:
    SOUNDS[g + "_near"] = (4, lambda g=g: gun(g, False))
    SOUNDS[g + "_own"] = (4, lambda g=g: gun(g, True))
    SOUNDS[g + "_far"] = (3, lambda g=g: far_gun(g))
    if g != "shotgun": SOUNDS[g + "_quiet"] = (4, lambda g=g: quiet_gun(g))
for k in ("open", "street", "room"): SOUNDS["tail_" + k] = (2, lambda k=k: tail(k))
SOUNDS |= {"crack": (6, crack), "whiz": (4, whiz), "ricochet": (5, ricochet)}
for k in ("concrete", "plaster", "wood", "sand", "steel", "flesh"): SOUNDS["impact_" + k] = (4, lambda k=k: impact(k))
for k in ("concrete", "wood", "sand", "steel"): SOUNDS["step_" + k] = (6, lambda k=k: step(k))
SOUNDS |= {"gear": (5, cloth), "fall": (3, body_fall), "hurt": (3, hurt), "casing": (5, casing), "palm": (4, palm)}
for k in ("dry", "magout", "magin", "bolt", "draw", "raise", "pin", "throw", "clink"): SOUNDS[k] = (3 if k in ("magout", "magin", "bolt", "clink", "raise") else 2, lambda k=k: handling(k))
SOUNDS |= {"blast_near": (3, explosion), "blast_far": (2, lambda: explosion(True)), "smoke_pop": (1, smoke_pop), "hiss": (1, hiss)}
for k in ("hit", "blocked", "beep", "chat", "horn", "ringing"): SOUNDS[k] = (1, lambda k=k: signal(k))


def save(path, x):
    x = x * 0.97 / max(0.97, np.max(np.abs(x)))
    with wave.open(path, "wb") as f:
        f.setnchannels(1 if x.ndim == 1 else 2); f.setsampwidth(2); f.setframerate(RATE)
        f.writeframes((x * 32767).astype("<i2").tobytes())

def main():
    global rng
    os.makedirs(OUT, exist_ok=True)
    only = sys.argv[1:]
    for name, (count, make) in SOUNDS.items():
        if only and name not in only: continue
        for i in range(1, count + 1):
            # Each file has its own seed, so changing one sound leaves the others alone.
            rng = np.random.default_rng(zlib.crc32(f"{name}{i}".encode()))
            save(f"{OUT}/{name}_{i}.wav", unit(make()) * 0.97)
    if not only or "wind" in only:
        rng = np.random.default_rng(3)
        with tempfile.TemporaryDirectory() as d:
            save(f"{d}/w.wav", wind())
            subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", f"{d}/w.wav", "-c:a", "libvorbis", "-q:a", "3", "-fflags", "+bitexact", "-flags:a", "+bitexact", f"{OUT}/wind_1.ogg"], check=True)

if __name__ == "__main__": main()
