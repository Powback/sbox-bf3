"""Verify metadata joins without loading any game payloads."""
from collections import Counter
import hashlib
import math
import sys
from pathlib import Path

index = Path(__file__).resolve().parents[1] / "Mount/Assets/bf3_index"


# Pass the runtime archives.cache to test the same index that a client loaded.
cached = {}
if len(sys.argv) == 2:
    data = Path(sys.argv[1]).read_bytes()
    assert hashlib.sha256(data[96:]).digest() == data[64:96], "invalid metadata cache"
    catalog, materials = data[96:].decode().split("\0")
    cached = {"catalog.txt": catalog, "bindings.txt": materials}


def read(name):
    if cached:
        for line in cached[name].splitlines():
            yield line.split("\t")
        return
    with (index / name).open(encoding="utf-8") as stream:
        for line in stream:
            yield line.rstrip("\n").split("\t")


textures = set()
models = {}
for row in read("catalog.txt"):
    if len(row) != 8:
        continue
    if row[0] == "MeshSet":
        models[row[2]] = {part.split(",")[9] for part in row[7].split(";")}
    elif row[7].split(",")[3] in {"DXT1", "DXT3", "DXT5", "NormalDXT1", "NormalDXT5RGA"}:
        textures.add(row[2])

bindings = {}
props = {}
for row in read("bindings.txt"):
    if row[0] == "prop":
        if row[2] in models:
            props[row[1]] = row[2]
    elif row[0] in {"color", "fallback", "shader"} and row[1] in models and row[3] in textures:
        key = (row[1], row[2])
        assert key not in bindings, key
        bindings[key] = row[3]

coverage = Counter()
for model, slots in models.items():
    mapped = sum((model, slot) in bindings for slot in slots)
    coverage["full" if mapped == len(slots) else "partial" if mapped else "unmapped"] += 1

sample = props["objects/litter_01/litter_01"]
assert bindings[sample, "0"] == "objects/litter_01/litter_01_d"
for sample in ("vehicles/9k22_tunguska_m/9k22_tunguska_m_mesh",
               "characters/civilians/generic_civilian07/generic_civilian07_head_mesh"):
    assert all((sample, slot) in bindings for slot in models[sample]), sample
print(f"{len(props)} prefabs, {len(bindings)} color bindings, model coverage {dict(coverage)}")

# These slots use shader texture references outside the mesh variation database.
suv = props["vehicles/paris_suv/paris_suv_static"]
assert bindings[suv, "0"] == "vehicles/paris_suv/suv_01_d"
assert bindings[suv, "2"] == "vehicles/paris_suv/suv_interior_d"
assert bindings[suv, "5"] == "vehicles/paris_suv/displays_d"
stairs = props["props/demo/frostbitedemo/stairs_01"]
assert bindings[stairs, "0"].endswith("/concrete_02_d")
assert bindings[stairs, "1"].endswith("/wood_01_d")

ground = {}
levels = {}
layouts = {}
scenes = Counter()
starts = Counter()
teams = {}
objectives = {}
lights = Counter()
subworlds = {}
references = set()
for row in read("bindings.txt"):
    if row[0] in ("scene", "light", "spawn", "objective") and row[-1].startswith("@"):
        references.add((row[1], int(row.pop()[1:])))
    if row[0] == "layout":
        assert row[3] == "tdm" and row[1] not in layouts
        layouts[row[1]] = row[2]
    elif row[0] == "subworld":
        _, level, index, parent, enabled, path = row
        assert 0 <= int(parent) < int(index) and enabled in ("0", "1") and path, row
        assert (level, int(index)) not in subworlds, row
        subworlds[level, int(index)] = int(parent)
        if int(parent):
            references.add((level, int(parent)))
    elif row[0] == "light":
        pose = tuple(map(float, row[2].split(",")))
        values = tuple(map(float, row[3].split(",")))
        assert len(pose) == 12 and all(map(math.isfinite, pose)), row
        assert len(values) == 7 and all(math.isfinite(v) and v >= 0 for v in values), row
        assert values[3] > 0 and values[4] > 0 and values[5] <= values[6] < 180, row
        lights[row[1]] += 1
    elif row[0] == "ground":
        assert len(row) == 4 and row[3] in textures, row
        assert 0 <= int(row[2]) < 256 and (row[1], row[2]) not in ground, row
        ground[row[1], row[2]] = row[3]
    elif row[0] == "level":
        assert len(row) == 4 and row[2] and row[3] in {"0", "1"}, row
        assert row[1] not in levels, row
        levels[row[1]] = row[3]
    elif row[0] == "scene" and row[2] in models:
        scenes[row[1]] += 1
    elif row[0] == "spawn":
        starts[row[1]] += 1
        if len(row) > 3:
            teams.setdefault(row[1], set()).add(row[3])
    elif row[0] == "objective":
        pose = tuple(map(float, row[2].split(",")))
        assert len(pose) == 12 and all(map(math.isfinite, pose)), row
        points = objectives.setdefault(row[1], set())
        assert pose[-3:] not in points, row
        points.add(pose[-3:])
if levels:
    assert set(levels) == set(scenes), set(levels) ^ set(scenes)
    assert not references.difference(subworlds), references.difference(subworlds)
    assert set(lights) <= set(levels)
    if cached:
        assert lights, "missing authored lights"
    print(f"{sum(lights.values())} local lights in {len(lights)} maps, {len(subworlds)} controlled subworlds")
    assert set(starts) <= set(levels)
    assert set(objectives) <= set(levels)
    playable = [key for key in objectives if {"1", "2"} <= teams.get(key, set())]
    print(f"{len(playable)} layouts with objectives and both team spawns")
    print(f"{len(levels)} scenes, {sum(t == '1' for t in levels.values())} with terrain, {len(starts)} with authored spawns")

if cached:
    assert {key for key, layer in ground} == {layouts.get(key,key) for key, terrain in levels.items() if terrain == "1"}
    for key, base in layouts.items():
        assert levels[key] == levels[base] and key not in objectives
    print(f"{len(layouts)} TDM layouts, {sum(starts[key]>0 for key in layouts)} with spawns")
    assert not any("puddle" in name for name in ground.values())
    if "mp_001" in levels:
        assert ground["mp_001", "0"].endswith("/asphalt_01_d")
        assert ground["mp_001", "5"].endswith("/rubble_01_d")
    print(f"{len(ground)} terrain layer bindings")
    caspian = []
    variants = set()
    for row in read("bindings.txt"):
        if row[0] == "scene" and row[1] == "mp_007":
            caspian.append(tuple(row[2:]))
        if row[0] == "variant" and row[3] in textures:
            variants.add((row[1], row[4]))
    if caspian:
        assert len(caspian) == len(set(caspian)), "overlapping duplicate placements"
        deployed = {p[0].split("/")[1] for p in caspian if p[0].startswith("vehicles/")}
        assert {"m1a2", "t90", "growleritv", "vdv_buggy"} <= deployed, "missing spawn layer props"
        tower = [p[0] for p in caspian if "bigradiotower" in p[0]]
        assert sum(p.endswith("/bigradiotower_mesh") for p in tower) == 1
        assert not any(p.endswith("_animation_ruin_mesh") for p in tower)
        assert bindings["architecture/storeroom_01/storeroom_01_destruction_mesh", "5"].endswith("/plasterbare02_d")
        house = "architecture/me_house01/me_house01_large_destruction_mesh"
        assert bindings[house, "3"].endswith("/plasterbare04_d")
        assert not any(p[0] == house.replace("_mesh", "_ruin_mesh") for p in caspian)
        assert any(row[0] == "tint" and row[1] == house and row[-1] == "3188520263"
                   for row in read("bindings.txt"))
        count = sum(len(p) == 3 and (p[0], p[2]) in variants for p in caspian)
        assert count > 0
        print(f"Caspian Border: {count} placements with diffuse overrides")
