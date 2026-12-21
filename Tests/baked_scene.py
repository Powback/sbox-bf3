"""Check a saved s&box scene after the editor finishes baking an imported level."""
import json
import sys
from pathlib import Path


def objects(nodes):
    for node in nodes:
        yield node
        yield from objects(node.get("Children", []))


def check(path):
    scene = json.loads(path.read_bytes())
    bake = scene["SceneProperties"]["Lightmap"]
    assert bake["Textures"]["Irradiance"]["Path"] and bake["LuxelSize"] > 0, "Missing bake"
    lights = models = 0
    for node in objects(scene["GameObjects"]):
        fixture = "bf3_light" in node.get("Tags", "").split(",")
        for component in node.get("Components", []):
            kind = component["__type"]
            if fixture and kind in ("Sandbox.PointLight", "Sandbox.SpotLight"):
                assert component.get("BakeLightIndex", -1) == -1, node["Name"]
                assert not component.get("BakedIntoIrradiance"), node["Name"]
                lights += 1
            if kind == "Sandbox.ModelRenderer" and str(component.get("Model")).startswith("mount://bf3/"):
                assert component.get("LightmapOffset") is None, node["Name"]
                models += 1
    assert lights and models, "Expected an imported level with local lights and geometry"
    print(f"PASS {lights} real-time fixtures and {models} mounted renderers without atlas offsets")


if __name__ == "__main__":
    check(Path(sys.argv[1]))
