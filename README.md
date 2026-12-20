# Battlefield 3 mount for s&box

Spawn Battlefield 3 props and prefabs directly from the Sandbox spawn menu. The mount reads models and textures from your own Steam copy of Battlefield 3.

## Install in s&box

1. Install **Battlefield 3** and **s&box** through Steam. Close s&box.
2. Download [**sbox-bf3.zip**](https://github.com/Powback/sbox-bf3/releases/latest/download/sbox-bf3.zip). Windows and Linux with Proton use the same ZIP.
3. In Steam, right-click **s&box → Manage → Browse local files**. Open the **mounts** folder and extract the ZIP there. Check that the file is at `sbox/mounts/BF3/package.local.bf3.dll`. Replace the old DLL if updating.
4. Start s&box, enable **Battlefield 3** in **Mounts**, then launch **Sandbox**.

The ZIP contains one DLL. No setup program, manual indexing, editor, Git or .NET SDK is needed.

## Spawn menu

Hold **Q** and choose a category.

| Where to look | What you can spawn |
| --- | --- |
| **Entities → Games → Battlefield 3** | Single objects and multi-part blueprints with box colliders. Try searching for `litter`. |
| **Props → Games → Battlefield 3** | Standalone models, including character meshes and vehicles. |

**Mounting Battlefield 3** can take a minute on first use. The mount scans archives in the background and caches the index locally. Later launches reuse it until the mount or archive files change. The mount reads model and texture data on demand.

## Mounted maps

In the Sandbox map picker, select **Battlefield 3** and choose a map. The first load can take several minutes and may stop responding while s&box prepares the models, textures and collision. The index cache does not cache the rendered scene. The console command `game facepunch.sandbox mount://bf3/maps/mp_007.scene` opens Caspian Border directly.

| Map | Scene ID | Terrain and spawn data |
| --- | --- | --- |
| Caspian Border | `mp_007` | Streaming tree heights, dominant ground layers and Conquest Large spawns |
| Scrapmetal | `xp2_factory` | Static geometry and deathmatch spawns |
| Operation 925 | `xp2_office` | Static geometry and deathmatch spawns |
| Donya Fortress | `xp2_palace` | Static geometry and deathmatch spawns |
| Ziba Tower | `xp2_skybar` | Static geometry and deathmatch spawns |

These experimental scenes use Sandbox rules. Missing mesh sections can leave gaps in buildings and collision. Lighting is approximate. Original objectives, scripted events, water simulation, destructible scenery and AI are unavailable.

## Feature support

| Feature | Status | Details |
| --- | --- | --- |
| Local archive loading | Supported | Reads CAS and SB chunks from the installed Steam game on demand. |
| Sandbox entities | Supported | Static, nested and grouped blueprints with mesh previews and per-part box colliders. |
| Sandbox props | Partial | Standalone models are separate from prefabs. Original BF3 physics shapes are unavailable. |
| Editor placement | Supported | Browse, drag, double-click and undo. Existing prefab links can break across editor reloads. |
| Geometry | Partial | Opaque LOD0 triangle sections with generated normals, original UVs and UV-derived tangents. No lower LODs or general transparent sections. Inline geometry is limited to terrain foliage. |
| Textures | Partial | 2D DXT1, DXT3, DXT5 and compatible packed normal formats with mipmaps. No cubemaps, arrays or volume textures. |
| Materials | Partial | Map objects and static groups select diffuse and normal textures by variation hash. BC1 and BC5 normals are converted for the s&box standard shader at up to 512 pixels per side. The mount approximates roughness, tint and tiling, checks for matching occlusion maps and uses two-sided foliage cutouts. Missing colors use gray. Frostbite shader graphs are not executed. |
| Characters and vehicles | Static only | Vehicle reference meshes and soldier customization meshes. No animation, AI, driving or working weapons. |
| Maps | Experimental | Five mounted scenes. StaticModelGroup placements come from EBX and Havok. Caspian includes static Conquest Large vehicle placements and terrain-following road strips. Vehicles do not respawn or drive. Caspian Border reads ground heights and mask layers on demand. |
| Terrain | Partial | Shared rendering and collision heights. Detailed tiles blend diffuse textures using the original mask weights at load time. Coarse tiles use a threshold to select a layer. Layer texture assignments are approximate. Caspian foliage uses the local terrain scattering rules with capped density. Crossed planes approximate distant trees. No dynamic terrain shader, wind or camera-facing billboards. |
| Effects | Partial | Effect blueprints can show static mesh particles. No particle simulation, sound or destruction. |
| Multiplayer | Untested | Each machine needs its own game installation and matching mount. |

## Troubleshooting

- **Battlefield 3 missing from Mounts** — check for an extra ZIP folder or a duplicate `BF3/BF3` folder, then restart s&box.
- **Spawn menu empty** — check that Steam detects Battlefield 3 (app 1238820). Open the Battlefield 3 category and wait for indexing to complete. Look for `BF3 registered` in `sbox/logs/sbox.log`.
- **Rebuild the cache** — close s&box and delete only `%LOCALAPPDATA%\sbox\BF3\archives.cache`. Under Proton this is inside the s&box prefix at `steamapps/compatdata/590830/pfx/drive_c/users/steamuser/AppData/Local/sbox/BF3/`.
- **Uninstall** — close s&box and remove `mounts/BF3/package.local.bf3.dll`. You can also delete the cache file.

## Development and editor tools

The release uses [Rime](https://github.com/ModdersLink/Rime/tree/8d441789cf3144add46c09559549f3b2ee309559) in memory. It ships no BF3 assets or precomputed asset lists.

For the optional source editor project, install Git and the .NET 10 SDK. Run `setup.cmd` or `bash setup.sh` from the repository. Pass the Battlefield 3 directory as the first argument for a secondary Steam library. These developer scripts fetch Rime and generate the editor fixture in `Mount/Assets/bf3_index/`. Open `Mount/bf3.sbproj` in the editor and drag or double-click an asset under **Battlefield 3 → prefabs** in an editable scene.

To package the client on Linux with Rime checked out under `.deps/Rime`, run `bash release.sh`. Set `SBOX_ROOT` for a custom s&box location. The script compiles against s&box and writes `.artifacts/dist/sbox-bf3.zip`. Set `BF3_WINE` and `WINEPREFIX` to run the registration test under Wine. Use `bash Mount/build.sh --client` to test the installed DLL.

To inspect a single resource in memory, use its exact catalog name.

```sh
dotnet Probe/bin/Debug/net10.0/Probe.dll decode "$BF3_ROOT" mesh objects/litter_01/litter_01_mesh
dotnet Probe/bin/Debug/net10.0/Probe.dll decode "$BF3_ROOT" texture textures/white
```
