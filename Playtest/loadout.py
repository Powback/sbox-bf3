"""Resolve installed Sandbox weapon definitions when staging the server."""
import json
import sys
from pathlib import Path


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def loadout(assets):
    choices = {}
    paths = {p.relative_to(assets).as_posix().lower(): p for p in assets.rglob("*.prefab")}
    for definition in assets.rglob("*.sent"):
        try:
            entity = read(definition)
            if entity.get("Category") != "Weapon" or entity.get("Developer"):
                continue
            name = entity["Prefab"].lower()
            for component in read(paths[name])["RootObject"]["Components"]:
                if not component.get("UsableByNpcs") or not component.get("PrimaryAmmoType"):
                    continue
                slot = int(component["PreferredSlot"])
                candidate = (int(component.get("SlotOrder", 0)), name)
                if slot not in choices or candidate < choices[slot]:
                    choices[slot] = candidate
        except (OSError, ValueError, TypeError, KeyError, AttributeError):
            continue
    return [choices[k][1] for k in sorted(choices)]


if __name__ == "__main__":
    assets = Path(sys.argv[1])
    weapons = loadout(assets)
    source = (Path(__file__).parent / "Assets/scripts/Conquest.csx").read_text()
    marker = "/* installed weapons */"
    assert source.count(marker) == 1
    script = source.replace(marker, ", ".join(map(json.dumps, weapons)))
    (assets / "scripts/Conquest.csx").write_text(script)
    print("Sandbox loadout", weapons or "using default items")
