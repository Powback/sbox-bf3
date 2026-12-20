# Battlefield 3 mount for s&box

Browse local Battlefield 3 models, textures and static props in the s&box editor. The mount reads your Steam installation on demand. No game files are bundled or exported.

## Quick start

1. Install Battlefield 3 and the s&box editor through Steam. Install [Git](https://git-scm.com/downloads) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Download and unzip this repository, or clone it. Keep the entire project together in a writable folder.
3. **Windows** — double-click `setup.cmd`. If prompted, enter the folder containing `Data\layout.toc`.

   **Linux** — open a terminal in the project folder and run `bash setup.sh`. For a secondary Steam library, run `bash setup.sh "/path/to/steamapps/common/Battlefield 3"`.
4. When setup reports **Ready**, open **Mount/bf3.sbproj** in the **s&box editor**. Open an editable scene.
5. In the Asset Browser, select **Battlefield 3 → prefabs**. Drag a prop into the viewport or double-click to place it in front of the camera. Undo works for both actions.

Try `prefabs/objects/litter_01/litter_01.prefab` first. Use `bf3_find litter_01` in the console to check registration.

## How it works

Setup downloads a pinned revision of [Rime](https://github.com/ModdersLink/Rime), builds the indexer, and scans the local game archives. The first run can take several minutes. Rerun setup after a game update. Each user needs their own installation and local index.

| Browser folder | Contents |
| --- | --- |
| models | Opaque LOD0 mesh sections with generated normals |
| textures | 2D DXT1, DXT3, DXT5 and compatible packed normal maps |
| prefabs | Static object blueprints with a renderer and approximate box collider |

The indexer looks up colors in mesh variations and shader databases. Some mappings are inferred from texture names. Unresolved sections use plain gray. The renderer uses neutral normal and occlusion inputs. Animation, interactive vehicles, destruction, glass and original collision shapes are unsupported. Mounted prefabs can lose their source link on editor reload.

## Troubleshooting

- **Empty browser or only text files** — rerun setup from the full project folder, then reopen the mount project. Look for `BF3 registered` in the console.
- **Missing game** — check the Steam installation. Passing a folder to setup only tells the indexer where to look. The editor still needs Steam to detect app 1238820.
- **Setup fails during download** — check Git, internet access and NuGet connectivity. Run `dotnet --list-sdks` and confirm a 10.x SDK is installed.

## Development

The generated metadata lives under `Mount/Assets/bf3_index/`. Keep it local along with `.deps/` and `.artifacts/`. No background service is needed.

After setup, run `python3 Tests/bindings.py` to check texture assignments. With `BF3_ROOT` set to the installation folder, run `dotnet run --project Tests -- "$BF3_ROOT"` to compare sampled archive reads against Rime. On Linux, `bash Mount/build.sh` compiles the mount against the local editor SDK.

To inspect a single resource in memory, use its exact catalog name.

```sh
dotnet Probe/bin/Debug/net10.0/Probe.dll decode "$BF3_ROOT" mesh objects/litter_01/litter_01_mesh
dotnet Probe/bin/Debug/net10.0/Probe.dll decode "$BF3_ROOT" texture textures/white
```
