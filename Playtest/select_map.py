"""Resolve a map name and ruleset using the mount's own metadata."""
from pathlib import Path
import re
import sys
import unicodedata


def normalize(text):
    return "".join(x for x in unicodedata.normalize("NFKD", text.casefold()) if x.isalnum())


def select(name, mode, prefix):
    if not mode and re.fullmatch(r"[a-z0-9_-]+", name) and "_" in name:
        return name
    caches = list(Path(prefix).glob("drive_c/users/*/AppData/Local/sbox/BF3/archives.cache"))
    if not caches:
        raise SystemExit("No index yet. Use the Asset Browser scene key for the first launch.")
    raw = max(caches, key=lambda p: p.stat().st_mtime).read_bytes()
    levels, layouts = {}, {}
    for line in raw[96:].split(b"\0", 1)[1].splitlines():
        if line.startswith((b"level\t", b"layout\t", b"objective\t")):
            kind, key, value, *_ = line.decode().split("\t")
            if kind == "level":
                levels[key] = value.split(" · ")[0]
            elif kind == "layout":
                layouts[key] = "tdm"
            else:
                layouts.setdefault(key, "conquest")
    query = normalize(name)
    mode = normalize(mode)
    if mode == "teamdeathmatch":
        mode = "tdm"
    keys = [k for k, title in levels.items()
            if (query in normalize(title) or normalize(k.removesuffix("_tdm")) == query)
            and (layouts.get(k) == mode if mode else not k.endswith("_tdm"))]
    if len(keys) != 1 or not re.fullmatch(r"[a-zA-Z0-9_-]+", keys[0]):
        raise SystemExit(f"Expected one installed layout for {name} {mode}. Matches: {keys}")
    return keys[0]


if __name__ == "__main__":
    print(select(*sys.argv[1:]))
