# Battlefield 3 mount for s&box

Browse local Battlefield 3 models, textures and static props in Sandbox and the s&box editor. The mount reads your Steam installation on demand. No game files are bundled or exported.

## Quick start

1. Install Battlefield 3 and s&box through Steam. Close the game before setup. The s&box editor is optional.
2. Download **sbox-bf3-win-x64.zip** or **sbox-bf3-linux-x64.zip** from [Releases](https://github.com/Powback/sbox-bf3/releases/latest) and extract it. The prebuilt packages include the runtime and indexer. GitHub’s “Source code” downloads require developer tools. Keep the entire project together in a writable folder.
3. **Windows** — double-click `setup.cmd`. If prompted, enter the folder containing `Data\layout.toc`.

   **Linux** — open a terminal in the project folder and run `bash setup.sh`. For a secondary Steam library, run `bash setup.sh "/path/to/steamapps/common/Battlefield 3"`.
4. Launch **s&box**, enable **Battlefield 3** in **Mounts**, then start Sandbox. Open the spawn menu (default **Q**) and choose **Entities → Games → Battlefield 3**. Use **Props → Games → Battlefield 3** for standalone models.

For nonstandard Steam libraries, pass both installation folders to setup. For example, run `bash setup.sh "/games/Battlefield 3" "/games/sbox"` or `setup.cmd "D:\Games\Battlefield 3" "D:\Games\sbox"`. Use `--editor-only` as the second argument to skip client installation.

## Feature support

| Feature | Status | Details |
| --- | --- | --- |
| Local archive loading | Supported | Reads CAS and SB chunks from the installed Steam game on demand. |
| Sandbox entities | Supported | Static object prefabs tagged as items, with a model preview and a box collider. |
| Sandbox props | Partial | Standalone models are separate from prefabs. Original BF3 physics shapes are unavailable. |
| Editor placement | Supported | Browse, drag, double-click and undo. Existing prefab links can break across editor reloads. |
| Geometry | Partial | Opaque LOD0 triangle sections with generated normals and UVs. No lower LODs, transparent sections or inline geometry. |
| Textures | Partial | 2D DXT1, DXT3, DXT5 and compatible packed normal formats with mipmaps. No cubemaps, arrays or volume textures. |
| Materials | Partial | Base colors from mesh variations and shader references. Some assignments are inferred. Missing colors use gray. Normal and occlusion inputs use neutral values. |
| Characters and vehicles | Static only | No animation, skeletons, AI, driving or working weapons. |
| Maps, audio, effects and destruction | Unsupported | No level conversion, sound playback, particles or destructible objects. |
| Multiplayer | Untested | Each machine needs its own game installation and matching mount. |

## Editor placement

Open **Mount/bf3.sbproj** in the s&box editor and open an editable scene. In the Asset Browser choose **Battlefield 3 → prefabs**. Drag into the viewport or double-click to place in front of the camera. Try `prefabs/objects/litter_01/litter_01.prefab`.

## Installation and updates

Setup scans your archives with [Rime](https://github.com/ModdersLink/Rime/tree/8d441789cf3144add46c09559549f3b2ee309559) and uses the bundled Roslyn compiler to generate a mount for your installed s&box version. Allow several minutes. The local client DLL includes the generated metadata for your installation. Keep it local. Rerun setup after game updates.

To reinstall from existing indexes after a code change, run `dotnet run --project Probe -- install` with an optional s&box directory. To uninstall, close s&box and remove only `mounts/BF3/package.local.bf3.dll` from the game folder.

## Troubleshooting

- **Missing spawn menu section** — verify the client DLL is installed, restart the game, enable the mount, then reopen the spawn menu. Check the game log for `BF3 registered`.
- **Empty browser or only text files** — rerun setup from the full project folder, then reopen the mount project. Look for `BF3 registered` in the console.
- **Missing game** — check the Steam installation. Passing a folder to setup only tells the indexer where to look. The editor still needs Steam to detect app 1238820.
- **Source setup fails during download** — check Git, internet access and NuGet connectivity. Run `dotnet --list-sdks` and confirm a 10.x SDK is installed.

## Development

For source builds, install [Git](https://git-scm.com/downloads) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The source setup scripts fetch Rime and build the indexer. After setup, run `bash release.sh` with zip installed to package both platforms.

The generated metadata lives under `Mount/Assets/bf3_index/`. Keep it local along with `.deps/` and `.artifacts/`. No background service is needed.

After setup, run `python3 Tests/bindings.py` to check texture assignments. With `BF3_ROOT` set to the installation folder, run `dotnet run --project Tests -- "$BF3_ROOT"` to compare sampled archive reads against Rime. On Linux, `bash Mount/build.sh` compiles the mount against the local editor SDK.

To test the installed DLL on Linux, set `BF3_WINE` to the path of a Wine executable and `WINEPREFIX` to a dedicated test prefix, then run `bash Mount/build.sh --client`. The harness checks that every registered prefab appears in the Sandbox item filter and resolves to a registered preview model.

To inspect a single resource in memory, use its exact catalog name.

```sh
dotnet Probe/bin/Debug/net10.0/Probe.dll decode "$BF3_ROOT" mesh objects/litter_01/litter_01_mesh
dotnet Probe/bin/Debug/net10.0/Probe.dll decode "$BF3_ROOT" texture textures/white
```
