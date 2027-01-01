"""Cuts one stride out of a .bvh recording as a loop, in the form tools/read_fbx.gd writes, for tools/make_moves.py.
Usage: python tools/read_bvh.py RECORDING.bvh FIRST_FRAME LAST_FRAME OUT.json

The two frames are the same moment of two strides, such as the right foot coming down. Needs numpy. Expects centimetres, a rest pose that stands along Z
and faces Y, and motion with Y up."""
import json, sys
import numpy as np


def read(path):
    """Names, parents, rest places, and for every frame where each joint is and how it is turned."""
    lines, joints, stack, now, k = open(path, errors="replace").read().split("\n"), [], [], None, 0
    while not lines[k].startswith("MOTION"):
        t = lines[k].split()
        if t and t[0] in ("ROOT", "JOINT"):
            joints.append(dict(name=t[1], parent=stack[-1] if stack else -1))
            now = len(joints) - 1
        elif t and t[0] == "End": now = -9
        elif t and t[0] == "{": stack.append(now)
        elif t and t[0] == "}": stack.pop()
        elif t and t[0] == "OFFSET" and now >= 0: joints[now]["off"] = np.array(t[1:4], float)
        elif t and t[0] == "CHANNELS" and now >= 0: joints[now]["channels"] = t[2:]
        k += 1
    step, data = float(lines[k + 2].split()[-1]), np.array([l.split() for l in lines[k + 3:] if l.strip()], float)
    n, c, places, turns = len(data), 0, [], []
    for j in joints:
        at, by = np.broadcast_to(j["off"], (n, 3)).copy(), np.broadcast_to(np.eye(3), (n, 3, 3))
        for channel in j["channels"]:
            axis, v, c = "XYZ".index(channel[0]), data[:, c], c + 1
            if channel.endswith("position"):
                at[:, axis] = v
                continue
            m, a, b = np.zeros((n, 3, 3)), (axis + 1) % 3, (axis + 2) % 3
            m[:, axis, axis], m[:, a, a], m[:, b, b] = 1, np.cos(np.radians(v)), np.cos(np.radians(v))
            m[:, b, a], m[:, a, b] = np.sin(np.radians(v)), -np.sin(np.radians(v))
            by = by @ m
        if j["parent"] >= 0: at, by = places[j["parent"]] + np.einsum("nij,nj->ni", turns[j["parent"]], at), turns[j["parent"]] @ by
        places.append(at), turns.append(by)
    return joints, step, np.stack(places, 1) / 100, np.stack(turns, 1)


def quaternion(t):
    k = np.array([[t[0, 0] - t[1, 1] - t[2, 2], 0, 0, 0], [t[1, 0] + t[0, 1], t[1, 1] - t[0, 0] - t[2, 2], 0, 0],
                  [t[2, 0] + t[0, 2], t[2, 1] + t[1, 2], t[2, 2] - t[0, 0] - t[1, 1], 0], [t[2, 1] - t[1, 2], t[0, 2] - t[2, 0], t[1, 0] - t[0, 1], np.trace(t)]])
    return np.linalg.eigh(k)[1][:, -1].tolist()


if __name__ == "__main__":
    first, last = int(sys.argv[2]), int(sys.argv[3])
    joints, step, at, by = read(sys.argv[1])
    hips = [j["name"] for j in joints].index("Hips")
    travel = (at[last, hips] - at[first, hips]) * [1, 0, 1]
    at, by = at.copy(), by.copy()
    # Into the first frames goes what really followed the last one, so that the end runs on into the start.
    spare = min(6, len(at) - last)
    for k in range(spare):
        t = k / spare
        t = t * t * (3 - 2 * t)
        at[first + k] = at[last + k] - travel + (at[first + k] - at[last + k] + travel) * t
        for i in range(len(joints)):
            u, _, v = np.linalg.svd(by[last + k, i] * (1 - t) + by[first + k, i] * t)
            by[first + k, i] = u @ v
    # Straight ahead is the way they go.
    x, _, z = travel / np.linalg.norm(travel)
    ahead = np.array([[z, 0, -x], [0, 1, 0], [x, 0, z]])
    at, by, travel = at @ ahead.T, ahead @ by, ahead @ travel
    at[last] = at[first] + travel
    by[last] = by[first]
    stands = np.array([[-1, 0, 0], [0, 0, 1], [0, 1, 0]])
    rest = []
    for j in joints: rest.append((rest[j["parent"]] if j["parent"] > 0 else 0) + (stands @ j["off"] / 100 if j["name"] != "Hips" else 0))
    json.dump(dict(bones=["x_" + j["name"] for j in joints], parents=[j["parent"] for j in joints], scale=[1], length=(last - first) * step,
                   rest=[[*np.asarray(r, float).reshape(-1).tolist()[:3], *quaternion(stands)] for r in [np.broadcast_to(x, 3) for x in rest]],
                   frames=[[x for i in range(len(joints)) for x in [*at[k, i].tolist(), *quaternion(by[k, i])]] for k in range(first, last + 1)]), open(sys.argv[4], "w"))
    print(f"{last - first} frames, {np.linalg.norm(travel) / (last - first) / step:.1f} m/s")
