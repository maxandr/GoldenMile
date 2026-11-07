"""Adds finger bones to a rigged character, measured from the mesh, and splits the Hand weights.

    blender -b Art/Blender/<Name>.blend --python Art/Blender/add_fingers.py -- <Name>

Works on any of our rigs (mesh <Name> + armature <Name>Rig with LeftHand/RightHand, T-pose, palms
down, facing -Y). For each hand:

- Fingers are found on the mesh itself: geodesic distance from the wrist along the mesh edges,
  then the merge tree of its level sets. Every finger is a branch that stays separate from the
  rest of the hand over a good share of the hand's length (short bumps such as nails are ignored),
  and the level at which it joins the hand is its web.
- The thumb is the most forward finger (-Y); the others are Index, Middle, Ring, Little from the
  front back. A hand with three fingers (Mariner) gets Index, Middle, Ring.
- Each finger gets three bones named after Unity's humanoid finger bones without spaces
  (LeftIndexProximal, LeftIndexIntermediate, LeftIndexDistal, ...; CharacterSetup maps them to
  "Left Index Proximal" etc.). They lie on the finger's centre line; the knuckle is set back into
  the palm from the web by a fixed share of the finger's length.
- Each vertex's Hand weight is re-split between Hand and the finger bones along the finger axis,
  with smooth blends at the joints (palm vertices take the nearest finger's axis, so the skin
  between the knuckles bends with the fingers).

Safe to run again: existing finger bones are removed first and their weights go back to Hand.
Run as a script it saves the .blend; then re-export (export_character_fbx.py -- <Name>).
rig_meshy_character.py calls add() itself after the feet.
"""
import heapq
import sys

import bpy
import numpy as np
from mathutils import Vector

FINGERS = ("Thumb", "Index", "Middle", "Ring", "Little")
PHALANGES = ("Proximal", "Intermediate", "Distal")

# Share of the whole finger (knuckle to tip) per phalanx, and the share hidden in the palm
# (knuckle to web).
FINGER_SPLIT = (0.45, 0.30, 0.25)
FINGER_HIDDEN = 0.15
THUMB_SPLIT = (0.40, 0.33, 0.27)
THUMB_HIDDEN = 0.30

MIN_PERSISTENCE = 0.1  # share of the hand (wrist to fingertip) a branch must stay separate


def finger_bone_names(side):
    return [side + f + p for f in FINGERS for p in PHALANGES]


def _remove_fingers(rig, mesh):
    groups = {g.name: g for g in mesh.vertex_groups}
    for side in ("Left", "Right"):
        hand = groups.get(side + "Hand")
        olds = [groups[n] for n in finger_bone_names(side) if n in groups]
        if hand is None or not olds:
            continue
        idx = {g.index for g in olds}
        for v in mesh.data.vertices:
            extra = sum(e.weight for e in v.groups if e.group in idx)
            if extra > 0:
                cur = next((e.weight for e in v.groups if e.group == hand.index), 0.0)
                hand.add([v.index], cur + extra, "REPLACE")
        for g in olds:
            mesh.vertex_groups.remove(g)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    eb = rig.data.edit_bones
    for side in ("Left", "Right"):
        for n in finger_bone_names(side):
            if n in eb:
                eb.remove(eb[n])
    bpy.ops.object.mode_set(mode="OBJECT")


def _smooth(x):
    x = min(1.0, max(0.0, x))
    return x * x * (3 - 2 * x)


def _measure_hand(P, adj, wrist, axis, hand_len, forearm_len):
    """Returns the fingers of one hand: dicts with region (vertex ids), tip, web level."""
    proj = (P - wrist) @ axis
    # Measured from the middle of the forearm: some thumbs start at or behind the wrist joint.
    near = proj > -0.7 * forearm_len
    perp = np.linalg.norm((P - wrist) - np.outer(proj, axis), axis=1)
    # The hand is the mesh island with most vertices around the Hand bone (sleeves, cuffs and
    # gloves are often separate islands; a gloved hand does not reach into the forearm).
    in_hand = np.zeros(len(P), bool)
    seen = np.zeros(len(P), bool)
    best = 0
    for s in np.nonzero(near)[0]:
        if seen[s]:
            continue
        island, stack = [], [s]
        seen[s] = True
        while stack:
            i = stack.pop()
            island.append(i)
            for j in adj[i]:
                if near[j] and not seen[j]:
                    seen[j] = True
                    stack.append(j)
        island = np.array(island)
        score = np.count_nonzero((proj[island] > 0) & (proj[island] < hand_len) & (perp[island] < 0.5 * hand_len))
        if score > best:
            best = score
            in_hand[:] = False
            in_hand[island] = True
    start = max(-0.5 * forearm_len, proj[in_hand].min() + 0.05 * hand_len)
    dist = np.full(len(P), np.inf)
    heap = []
    for i in np.nonzero(in_hand & (proj <= start))[0]:
        dist[i] = 0.0
        heap.append((0.0, int(i)))
    heapq.heapify(heap)
    while heap:
        d, i = heapq.heappop(heap)
        if d > dist[i]:
            continue
        for j in adj[i]:
            if not in_hand[j]:
                continue
            nd = d + float(np.linalg.norm(P[i] - P[j]))
            if nd < dist[j]:
                dist[j] = nd
                heapq.heappush(heap, (nd, j))

    hand = [i for i in np.nonzero(np.isfinite(dist) & (dist > 0))[0]]
    hand.sort(key=lambda i: -dist[i])
    extent = proj[in_hand].max()  # wrist to the furthest fingertip

    # Merge tree of the superlevel sets {dist >= t}, t going down.
    parent = {}
    birth = {}   # root -> (max dist, tip vertex)
    deaths = []  # (tip, birth, merge level)

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for i in hand:
        parent[i] = i
        roots = {find(j) for j in adj[i] if j in parent and j != i}
        if not roots:
            birth[i] = (dist[i], i)
            continue
        roots = sorted(roots, key=lambda r: -birth[r][0])
        keep = roots[0]
        for r in roots[1:]:
            deaths.append((birth[r][1], birth[r][0], dist[i], birth[keep][1]))
            parent[r] = keep
        parent[i] = keep

    print("[fingers] branch persistence / hand extent:",
          sorted((round((b - level) / extent, 3) for _, b, level, _ in deaths), reverse=True)[:8])
    significant = [(tip, level, killer) for tip, b, level, killer in deaths if b - level > MIN_PERSISTENCE * extent and proj[tip] > 0]
    branches = [(tip, level) for tip, level, _ in significant]
    # The longest branch never dies: its web is the highest level at which a finger joins it.
    oldest_tip = hand[0]
    branches.append((oldest_tip, max([level for _, level, k in significant if k == oldest_tip], default=0.0)))

    fingers = []
    for tip, level in branches:
        # The finger: vertices above the web level connected to the tip.
        region, stack, seen = [], [tip], {tip}
        while stack:
            i = stack.pop()
            region.append(i)
            for j in adj[i]:
                if j not in seen and np.isfinite(dist[j]) and dist[j] > level:
                    seen.add(j)
                    stack.append(j)
        fingers.append({"tip": tip, "level": level, "region": region})
    return fingers, dist, proj


def _finger_line(P, dist, f):
    """Centre line of a finger: (point, direction, s_web, s_tip) from slice centroids."""
    region = np.array(f["region"])
    d = dist[region]
    lo, hi = f["level"], d.max()
    cents = []
    for k in range(8):
        a = lo + (hi - lo) * k / 8
        b = lo + (hi - lo) * (k + 1) / 8
        m = (d >= a) & (d <= b)
        if m.sum() >= 3:
            cents.append(P[region[m]].mean(0))
    cents = np.array(cents)
    c0 = cents.mean(0)
    direction = np.linalg.svd(cents - c0)[2][0]
    tip = P[f["tip"]]
    if (tip - c0) @ direction < 0:
        direction = -direction
    s = (P[region] - c0) @ direction
    return c0, direction, float(cents[0] @ direction - c0 @ direction), float(s.max())


def add(rig, mesh):
    if bpy.context.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    _remove_fingers(rig, mesh)

    mw = mesh.matrix_world
    P = np.array([(mw @ v.co)[:] for v in mesh.data.vertices])
    height = P[:, 2].max() - P[:, 2].min()
    adj = [[] for _ in range(len(P))]
    for e in mesh.data.edges:
        a, b = e.vertices
        adj[a].append(b)
        adj[b].append(a)

    rw = rig.matrix_world
    chains = {}
    for side in ("Left", "Right"):
        hb = rig.data.bones[side + "Hand"]
        wrist = np.array((rw @ hb.head_local)[:])
        axis = np.array((rw @ hb.tail_local)[:]) - wrist
        hand_len = float(np.linalg.norm(axis))
        axis /= hand_len
        fingers, dist, proj = _measure_hand(P, adj, wrist, axis, hand_len, rig.data.bones[side + "LowerArm"].length)
        for f in fingers:
            f["line"] = _finger_line(P, dist, f)
            f["y"] = P[f["region"]].mean(0)[1]
        fingers.sort(key=lambda f: f["y"])
        if len(fingers) > 5:
            print(f"[fingers] {mesh.name} {side}: {len(fingers)} branches, keeping the 5 longest")
            keep = sorted(fingers, key=lambda f: -len(f["region"]))[:5]
            fingers = [f for f in fingers if f in keep]
        names = FINGERS[:len(fingers)] if len(fingers) < 2 else ("Thumb",) + FINGERS[1:len(fingers)]
        thumb_level = fingers[0]["level"]
        if any(f["level"] < thumb_level for f in fingers[1:]):
            print(f"[fingers] WARNING {mesh.name} {side}: the most forward finger is not the one "
                  f"joining the hand first; check the thumb by eye")
        chain = []
        for name, f in zip(names, fingers):
            c0, d, s_web, s_tip = f["line"]
            split, hidden = (THUMB_SPLIT, THUMB_HIDDEN) if name == "Thumb" else (FINGER_SPLIT, FINGER_HIDDEN)
            length = (s_tip - s_web) / (1 - hidden)
            joints = [s_tip - length]
            for share in split:
                joints.append(joints[-1] + share * length)
            pts = [c0 + d * s for s in joints]
            chain.append((name, f, c0, d, joints, pts))
            print(f"[fingers] {mesh.name} {side}{name}: length {length:.3f} m, "
                  f"{len(f['region'])} verts, web at {f['level']:.3f}, "
                  f"tip {np.round(P[f['tip']] - wrist, 3)}")
        chains[side] = (chain, dist)

    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    eb = rig.data.edit_bones
    inv = rw.inverted()
    for side, (chain, _) in chains.items():
        for name, f, c0, d, joints, pts in chain:
            prev = side + "Hand"
            for k, ph in enumerate(PHALANGES):
                b = eb.new(side + name + ph)
                b.head = inv @ Vector(pts[k])
                b.tail = inv @ Vector(pts[k + 1])
                b.align_roll(Vector((0, 0, 1)))
                b.parent = eb[prev]
                b.use_connect = k > 0
                b.use_deform = True
                prev = b.name
    bpy.ops.object.mode_set(mode="OBJECT")

    for side, (chain, dist) in chains.items():
        hand = mesh.vertex_groups[side + "Hand"]
        groups = {name: [mesh.vertex_groups.new(name=side + name + ph) for ph in PHALANGES]
                  for name, *_ in chain}
        member = {}
        for name, f, *_ in chain:
            for i in f["region"]:
                member[i] = name
        lines = {name: (c0, d, joints) for name, f, c0, d, joints, pts in chain}
        for v in mesh.data.vertices:
            i = v.index
            if not np.isfinite(dist[i]):
                continue
            wh = next((e.weight for e in v.groups if e.group == hand.index), 0.0)
            if wh <= 0:
                continue
            p = P[i]
            if i in member:
                name = member[i]
            else:
                def off(n):
                    c0, d, joints = lines[n]
                    s = (p - c0) @ d
                    return np.linalg.norm(p - (c0 + d * s)) if s > joints[0] else np.inf
                name = min(lines, key=off)
                if not np.isfinite(off(name)):
                    continue
            c0, d, joints = lines[name]
            s = float((p - c0) @ d)
            length = joints[-1] - joints[0]
            b0, b1 = 0.15 * length, 0.07 * length
            k0 = _smooth((s - (joints[0] - b0)) / (2 * b0))
            k1 = _smooth((s - (joints[1] - b1)) / (2 * b1))
            k2 = _smooth((s - (joints[2] - b1)) / (2 * b1))
            parts = (k0 * (1 - k1), k0 * k1 * (1 - k2), k0 * k1 * k2)
            if k0 <= 0:
                continue
            hand.add([i], wh * (1 - k0), "REPLACE")
            for g, w in zip(groups[name], parts):
                if w > 0:
                    g.add([i], wh * w, "REPLACE")


if __name__ == "__main__":
    name = sys.argv[sys.argv.index("--") + 1]
    add(bpy.data.objects[name + "Rig"], bpy.data.objects[name])
    bpy.ops.wm.save_mainfile()
    print("Saved", bpy.data.filepath)
