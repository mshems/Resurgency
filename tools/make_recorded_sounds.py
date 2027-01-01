#!/usr/bin/env python3
"""Makes game/sounds/real_*.wav for everything but loud gunshots, from recordings that are free to use (CC0). Needs numpy, scipy and ffmpeg.

SOURCES below names the page of each set on https://opengameart.org/content/. Unpack each into a folder of that name. The numbered files are
on https://freesound.org/s/NUMBER and go into a folder called freesound (the page's preview mp3 is enough). Then run:
    tools/make_recorded_sounds.py FOLDER
Each sound is brought to the same loudness as the made-up one it stands in for.
"""
import functools, os, subprocess, sys, zlib
import numpy as np
from scipy.signal import resample_poly
import make_sounds as synth
from make_sounds import RATE, band, env, fade, squash, time, unit

SOURCES = {
    "freesound": "freesound",
    "steps": "fantozzis-footsteps-grasssand-stone",         # Fantozzi, cut by qubodup
    "hits": "75-cc0-breaking-falling-hit-sfx",              # rubberduck
    "mixed": "100-cc0-sfx",                                 # rubberduck
    "blows": "impact",                                      # qubodup
    "metal": "metal-impact-sounds",                         # BMacZero
    "clips": "gun-reload-sound-effects",                    # BMacZero
    "airsoft": "gun-reload-sounds",                         # SpringySpringo
    "handgun": "handgun-reload-sound-effect",               # zer0_sol
    "clicks": "equipment-clicks-iii",                       # LFA
    "planks": "wood-and-metal-sound-effects-volume-2",      # Ogrebane
}

def layer(source, file, gain=1.0, pitch=1.0, at=0.0, start=None, length=None, low=None, high=None, decay=None):
    """One recording in a sound. start and length cut a piece out of it, in seconds, otherwise it begins at its first loud moment."""
    return dict(locals())

def stone(i): return layer("steps", f"Fantozzi-Stone{'LR'[i % 2]}{i // 2 + 1}.flac")
def sand(i): return layer("steps", f"Fantozzi-Sand{'LR'[i % 2]}{i // 2 + 1}.flac")
def with_(x, **more): return {**x, **more}

# Every sound: how long it may be, and one list of layers for each file to make.
SOUNDS = {
    "step_concrete": (0.40, [[with_(stone(i), low=60), layer("mixed", "slam_03.ogg", 0.5, 0.9 + 0.05 * i, high=350, decay=0.05)] for i in range(6)]),
    "step_sand": (0.42, [[with_(sand(i), pitch=0.9)] for i in range(6)]),
    "step_wood": (0.42, [[with_(stone(i), gain=0.45, high=3500), layer("hits", f"bfh1_wood_hit_0{1 + i % 3}.ogg", 1.0, 0.72 + 0.04 * i, high=2500)] for i in range(6)]),
    "step_steel": (0.55, [[with_(stone(i), gain=0.6), layer("mixed", f"metal_{n:02}.ogg", 0.7, 1.1, decay=0.12)] for i, n in enumerate((1, 3, 5, 7, 8, 9))]),
    "impact_concrete": (0.55, [
        [layer("hits", "bfh1_rock_hit_01.ogg"), layer("hits", "bfh1_rock_falling_04.ogg", 0.6), layer("hits", "bfh1_rock_breaking_03.ogg", 0.35, at=0.02), layer("blows", "qubodupImpactStone.flac", 0.45, 1.3)],
        [layer("hits", "bfh1_rock_falling_08.ogg"), layer("blows", "qubodupImpactStone.flac", 0.5, 1.5), layer("hits", "bfh1_rock_falling_06.ogg", 0.4, at=0.03)],
        [layer("hits", "bfh1_rock_falling_07.ogg"), layer("hits", "bfh1_rock_hit_01.ogg", 0.7, 0.8), layer("hits", "bfh1_rock_falling_05.ogg", 0.4, at=0.03), layer("blows", "qubodupImpactStone.flac", 0.45, 1.6)],
        [layer("hits", "bfh1_rock_falling_04.ogg", 1.0, 0.85), layer("hits", "bfh1_rock_hit_01.ogg", 0.7, 1.15), layer("hits", "bfh1_rock_falling_09.ogg", 0.4, at=0.03), layer("blows", "qubodupImpactStone.flac", 0.45, 1.15)]]),
    "impact_plaster": (0.45, [
        [layer("hits", "bfh1_wood_breaking_04.ogg", 0.8, 0.85, high=5000), layer("hits", "bfh1_rock_falling_02.ogg", 0.7), layer("hits", f"bfh1_hit_0{n}.ogg", 0.5)] for n in (6, 7, 8)] +
        [[layer("hits", "bfh1_wood_breaking_01.ogg", 0.8, 0.8, high=5000), layer("hits", "bfh1_rock_falling_02.ogg", 0.7, 1.15)]]),
    "impact_wood": (0.40, [[layer("planks", f"wood{n}.aif"), layer("hits", f"bfh1_wood_breaking_0{b}.ogg", 0.5)] for n, b in ((3, 1), (8, 3), (12, 4), (17, 2))]),
    "impact_sand": (0.45, [[with_(sand(i), pitch=0.6, high=5000), layer("mixed", f"slam_0{n}.ogg", 0.7, 0.9, high=700, decay=0.05)] for i, n in ((0, 2), (1, 3), (3, 2), (4, 3))]),
    "impact_steel": (0.90, [
        [layer("blows", "qubodupImpactMetal.flac"), layer("metal", "bing1.wav", 0.5)],
        [layer("planks", "metal5.aif"), layer("metal", "bong1.wav", 0.5, 1.3)],
        [layer("planks", "metal6.aif"), layer("metal", "bing1.wav", 0.5, 0.85)],
        [layer("planks", "metal7.aif"), layer("hits", "bfh1_metal_hit_02.ogg", 0.6)]]),
    "impact_flesh": (0.35, [[layer("blows", f"qubodupImpactMeat0{n}.flac", 1.0, p, high=4000), layer("mixed", "hit_04.ogg", 0.6, p)] for n, p in ((1, 0.8), (2, 0.9), (1, 0.95), (2, 1.05))]),
    "casing": (0.45, [[layer("hits", f, 1.0, p, low=1500)] for f, p in (("bfh1_metal_falling_03.ogg", 1.2), ("bfh1_metal_falling_05.ogg", 1.2), ("bfh1_metal_falling_04.ogg", 1.35), ("bfh1_metal_hit_01.ogg", 1.1), ("bfh1_metal_falling_05.ogg", 1.4))]),
    "palm": (0.30, [[layer("blows", f"qubodupImpactMeat0{n}.flac", 1.0, p, low=150, high=3500), with_(sand(i), gain=0.35, high=6000)] for n, p, i in ((1, 1.3, 0), (2, 1.35, 1), (1, 1.45, 3), (2, 1.2, 4))]),
    "clink": (0.35, [[layer("metal", f"clink{n}.wav")] for n in ("1_0", "2", "3")]),
    "pin": (0.40, [[layer("mixed", f"key_open_0{n}.ogg")] for n in (1, 2)]),
    "dry": (0.14, [[layer("clicks", "equipment_clicks3.wav", start=s - 0.01, length=0.14)] for s in (0.21, 0.88)]),
    "magout": (0.40, [[layer("airsoft", "assaultriflereload1_0.wav", start=0.18, length=0.4)], [layer("clips", "clipload2.wav")], [layer("airsoft", "gunreload1.wav", start=0.12, length=0.4)]]),
    "magin": (0.40, [[layer("airsoft", "assaultriflereload1_0.wav", start=1.0, length=0.19), layer("metal", "thud3.wav", 0.4, at=0.05)], [layer("handgun", "reload.wav", start=0.6, length=0.35), layer("metal", "thud3.wav", 0.4, 1.1, at=0.05)], [layer("clips", "clipload1.wav"), layer("metal", "thud3.wav", 0.4, 0.9, at=0.06)]]),
    "bolt": (0.40, [[layer("airsoft", "gunreload1.wav", start=1.27, length=0.31)], [layer("airsoft", "shotguncock_0.wav")], [layer("handgun", "reload.wav", start=1.0, length=0.45)]]),
    # Explosive targets and an oxyhydrogen blast close by, dynamite and a construction site far off.
    "blast_near": (2.8, [
        [layer("freesound", "530162.mp3", pitch=0.85), layer("freesound", "734099.mp3", 0.6, 0.6, high=900)],         # wyskoj, modusmogulus
        [layer("freesound", "530163.mp3", pitch=0.85), layer("freesound", "734099.mp3", 0.6, 0.55, high=900)],
        [layer("freesound", "734099.mp3", pitch=0.7), layer("freesound", "530162.mp3", 0.6, 0.7)]]),
    "blast_far": (2.8, [[layer("freesound", f, high=1600)] for f in ("251401.mp3", "160798.mp3", "97896.mp3")]),     # felix.blume, Evan Cruder, Ohrwurm
    # Suppressed pistols, and for the rifle the same slowed down, with the blast of a suppressed .50 rifle under it.
    "light_rifle_quiet": (0.40, [[layer("freesound", "828790.mp3", 1.0, p, start=s, length=0.35), layer("freesound", "737570.mp3", 0.5, 1.1, length=0.2, decay=0.03)] for s, p in ((0.013, 0.8), (0.765, 0.8), (1.465, 0.8))]
        + [[layer("freesound", "627087.mp3", 1.0, 0.85, length=0.35), layer("freesound", "737570.mp3", 0.5, 1.2, length=0.2, decay=0.03)]]),     # areniporgen, Clutvh
    "heavy_rifle_quiet": (0.50, [[layer("freesound", "737570.mp3", 1.0, p, length=0.45, decay=0.07), layer("freesound", "828790.mp3", 0.5, 0.75, start=s, length=0.35)] for p, s in ((1.0, 0.013), (1.06, 0.765), (0.95, 1.465), (1.1, 0.013))]),
    "pistol_quiet": (0.35, [[layer("freesound", "828790.mp3", start=s, length=0.3)] for s in (0.013, 0.765, 1.465)] + [[layer("freesound", "867604.mp3", length=0.3), layer("freesound", "827945.mp3", 0.6)]]),     # areniporgen, Biro2131
}

@functools.cache
def load(path):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"], capture_output=True, check=True).stdout
    return np.frombuffer(raw, "<f4").astype(float)

def find(folder, file):
    for d, _, files in os.walk(folder):
        if file in files: return os.path.join(d, file)
    raise SystemExit(f"{file} is not in {folder}")

def cut(l, folder):
    x = load(find(os.path.join(folder, SOURCES[l["source"]]), l["file"]))
    if l["start"] is None:
        # Just before the first loud moment, so that nothing sounds late.
        loud = np.flatnonzero(np.abs(x) > 0.12 * np.max(np.abs(x)))[0]
        x = x[max(0, loud - int(0.002 * RATE)):]
    else: x = x[int(l["start"] * RATE):]
    if l["length"]: x = fade(x[:int(l["length"] * RATE)], 0.02)
    if l["pitch"] != 1: x = resample_poly(x, 100, round(100 * l["pitch"]))
    x = band(np.concatenate([x, np.zeros(256)]), l["low"] or 35, l["high"])
    if l["decay"]: x = x * env(time(len(x) / RATE + 0.001)[:len(x)], 0, l["decay"])
    return unit(x)

def loudness(x):
    """The loudest tenth of a second, with the deep end counted less, as the ear does."""
    n = int(0.1 * RATE)
    y = np.concatenate([band(x, 180, order=1), np.zeros(n)]) ** 2
    total = np.cumsum(y)
    return np.sqrt(np.max(total[n:] - total[:-n]) / n)

def as_loud_as(x, target):
    """Quieter by turning down, louder by overloading, because the peak has no room left."""
    x = unit(x)
    if loudness(x) >= target: return x * target / loudness(x)
    low, high = 0.05, 20
    for _ in range(25):
        mid = (low + high) / 2
        if loudness(unit(squash(x, mid))) < target: low = mid
        else: high = mid
    return unit(squash(x, high))

def main():
    folder, only = sys.argv[1], sys.argv[2:]
    for name, (seconds, files) in SOUNDS.items():
        if only and name not in only: continue
        count, make = synth.SOUNDS[name]
        made_up = []
        for i in range(1, count + 1):
            synth.rng = np.random.default_rng(zlib.crc32(f"{name}{i}".encode()))
            made_up.append(loudness(unit(make())))
        for i, layers in enumerate(files, 1):
            x = np.zeros(int(seconds * RATE))
            for l in layers:
                piece, at = cut(l, folder), int(l["at"] * RATE)
                piece = piece[:len(x) - at]
                x[at:at + len(piece)] += piece * l["gain"]
            x = fade(x, 0.25 * seconds)
            synth.save(f"{synth.OUT}/real_{name}_{i}.wav", as_loud_as(x, float(np.median(made_up))) * 0.97)

if __name__ == "__main__": main()
