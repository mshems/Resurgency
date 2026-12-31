#!/usr/bin/env python3
"""Makes game/sounds/real_*.wav from recordings of real guns. Needs numpy, scipy and ffmpeg.

The recordings are "The Free Firearm Sound Library" by Ben Jaszczak, Brian Nelson, Kevin Heras and Matthew Nanney, given to the public domain (CC0):
https://opengameart.org/content/the-free-firearm-sound-library
Download the prepared library there, unpack it and run:  tools/make_recorded_guns.py "path/to/Prepared SFX Library"

A microphone hears a shot as a very short, dry pop. So each take is squeezed to bring up what follows the first peak,
given a little of the thump from make_sounds.py, and brought to the same loudness as the made-up sound it stands in for.
"""
import os, subprocess, sys, zlib
import numpy as np
from scipy.ndimage import maximum_filter1d
from scipy.signal import fftconvolve
import make_sounds as synth
from make_sounds import RATE, band, drop, env, fade, place, puff, squash, time, unit

# The take from close by, the take from further off, how much thump to add and how much to brighten it.
GUNS = {
    "light_rifle": (["AR-15/D_32P.wav"], "AR-15/D_24P.wav", 0.22, 1.6),
    "heavy_rifle": (["Mosin Nagant/M_21P.wav"], "Mosin Nagant/M_26P.wav", 0.16, 1.9),
    "pistol": (["Walther PPQ/X_39P.wav"], "Walther PPQ/X_31P.wav", 0.16, 1.0),
    "shotgun": (["Nova/O_21P.wav", "Mossberg/N_30P.wav"], "Nova/O_17P.wav", 0.14, 1.9),
}

def load(path):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-ar", str(RATE), "-f", "f32le", "-"], capture_output=True, check=True).stdout
    return np.frombuffer(raw, "<f4").reshape(-1, 2).T.astype(float)

def shots(x, seconds):
    """Every shot in a take, each side of the microphone pair as a take of its own."""
    loud = np.max(np.abs(x), 0)
    found, at = [], 0
    while at < x.shape[1]:
        over = np.flatnonzero(loud[at:] > 0.3 * loud.max())
        if len(over) == 0: break
        start = max(0, at + over[0] - int(0.001 * RATE))
        if start + int(seconds * RATE) <= x.shape[1]: found += [side[start:start + int(seconds * RATE)] for side in x]
        at = start + int(1.5 * RATE)
    return found

def squeeze(x, ratio, floor):
    """Brings quiet parts closer to the peak, but nothing by more than the floor allows, so the hiss stays down."""
    n = int(0.004 * RATE)
    size = maximum_filter1d(np.abs(x), n) + 1e-9
    size = np.convolve(size, np.hanning(n) / np.hanning(n).sum(), "same") / np.max(np.abs(x))
    return x * np.minimum(np.maximum(size, 1e-5) ** (1 / ratio - 1), 10 ** (floor / 20))

def power(x, seconds=0.12): return np.sqrt(np.mean(x[:int(seconds * RATE)] ** 2))

def as_loud_as(x, target):
    """Overloads the sound until it is as loud as the target at the same peak."""
    low, high = 0.5, 40
    for _ in range(30):
        mid = (low + high) / 2
        if power(unit(squash(unit(x), mid))) < target: low = mid
        else: high = mid
    return unit(squash(unit(x), high))

def near(take, name, thump, bright, own):
    g = synth.GUNS[name]
    # The library was cut for a full, round sound. In a game the snap has to come through.
    take = band(take, 60) + bright * band(take, 1500, order=1) + bright * band(take, 4000, order=1)
    x = squeeze(take, 2.4, 24)[:int(0.5 * RATE)]
    # The echo is the game's job, because it depends on the surroundings.
    x = unit(x) * env(time(0.5), 0, g["body"] * 2.6, 0.9)
    parts = [(0, 1, x), (0.0005, thump, drop(0.4, *g["thump"], 0.018, g["hold"]))]
    if own: parts += [(0, 0.16, unit(synth.action(1.25 if name in ("heavy_rifle", "shotgun") else 1.0)))]
    return place(0.55, *parts)

def far(take, name):
    ir = np.zeros(int(1.0 * RATE)); ir[0] = 1
    t = time(1.0)
    ir += 0.022 * synth.noise(1.0) * np.exp(-t / 0.22) * np.clip(t / 0.02, 0, 1)
    y = fftconvolve(squeeze(take, 1.6, 14), ir)[:int(1.5 * RATE)]
    return unit(band(y, 45, 450)) + 0.35 * unit(band(y, 450, 2400))

def main():
    library = sys.argv[1]
    def made(name, i, x): synth.save(f"{synth.OUT}/real_{name}_{i}.wav", x * 0.97)
    for name, (close, away, thump, bright) in GUNS.items():
        takes = [s for f in close for s in shots(load(f"{library}/{f}"), 0.6)]
        # Different shots first, then the other side of the same ones.
        takes = (takes[0::2] + takes[1::2])[:4]
        for i, take in enumerate(takes, 1):
            for own in (False, True):
                kind = "own" if own else "near"
                synth.rng = np.random.default_rng(zlib.crc32(f"{name}_{kind}{i}".encode()))
                target = power(unit(synth.gun(name, own)))
                made(f"{name}_{kind}", i, fade(as_loud_as(near(take, name, thump, bright, own), target), 0.1))
        distant = shots(load(f"{library}/{away}"), 1.5)
        for i, take in enumerate((distant[0::2] + distant[1::2])[:3], 1):
            synth.rng = np.random.default_rng(zlib.crc32(f"{name}_far{i}".encode()))
            target = power(unit(synth.far_gun(name)), 0.5)
            x = far(take, name)
            made(f"{name}_far", i, fade(unit(squash(unit(x), 1.6)), 0.4) * min(1, target / power(unit(squash(unit(x), 1.6)), 0.5)))

if __name__ == "__main__": main()
