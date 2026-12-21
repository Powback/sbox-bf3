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

**Mounting Battlefield 3** can take a minute on first use. The mount starts scanning in the background when s&box detects BF3 and caches the index locally. Opening a map before indexing completes can still block until the scan finishes. Later launches reuse it until the mount or archive files change. The mount reads model and texture data on demand.

## Mounted maps

In the Sandbox map picker, select **Battlefield 3** and choose a map. The first load can take several minutes and may stop responding while s&box prepares the models, textures and collision. The index cache does not cache the rendered scene. The console command `game facepunch.sandbox mount://bf3/maps/mp_007.scene` opens Caspian Border directly.

The mount discovers levels from the installed archives, skips menus and follows sublevel references. It offers the default layout plus a separate Team Deathmatch scene wherever the game supplies one. An installation with all DLC yielded 47 base maps and 29 TDM layouts. The number depends on the installed content. File names use BF3 level IDs. The map picker uses English display names when available.

In the **BF3 source project**, open **Asset Browser → Mounts → Installed → Battlefield 3 → maps** and double-click a `.scene`. These are virtual assets. The regular **File → Open** dialog browses files on disk. If the folder is missing, right-click **Battlefield 3 → Reload** after indexing. Reopen an old scene tab after refreshing the mount.

These experimental scenes use Sandbox rules. Missing mesh sections can leave gaps in buildings and collision. Lighting is approximate. The mount imports water surfaces from Havok triangles where available. Water depth is estimated. Original gameplay logic, scripted events, destructible scenery and AI are unavailable.

## Feature support

| Feature | Status | Details |
| --- | --- | --- |
| Local archive loading | Supported | Reads CAS and SB chunks from the installed Steam game on demand. |
| Sandbox entities | Supported | Static, nested and grouped blueprints with mesh previews and per-part box colliders. |
| Sandbox props | Partial | Standalone models are separate from prefabs. Original BF3 physics shapes are unavailable. |
| Editor placement | Supported | Browse, drag, double-click and undo. Existing prefab links can break across editor reloads. |
| Geometry | Partial | Opaque LOD0 triangle sections with generated normals, original UVs and UV-derived tangents. No lower LODs or general transparent sections. Reads both streamed geometry and embedded mesh data. |
| Textures | Partial | 2D DXT1, DXT3, DXT5 and compatible packed normal formats with mipmaps. No cubemaps, arrays or volume textures. |
| Materials | Partial | Map objects and static groups select diffuse and normal textures by variation hash. BC1 and BC5 normals are converted for the s&box standard shader at up to 512 pixels per side. The mount approximates roughness, tint and tiling, checks for matching occlusion maps and uses two-sided foliage cutouts. Missing colors use gray. Frostbite shader graphs are not executed. |
| Characters and vehicles | Static only | Vehicle reference meshes and soldier customization meshes. No animation, AI, driving or working weapons. |
| Maps | Experimental | Archive-discovered scenes with EBX and Havok placements. Spawn points and static vehicles come from the selected layout. Vehicles do not respawn or drive. Campaign and co-op levels are scenery only. |
| Terrain | Partial | The mount reads terrain trees on demand for rendering and collision. Maps without a streaming tree rely on model geometry. Detailed tiles blend diffuse textures using the original mask weights at load time. Coarse tiles use a threshold to select a layer. Layer texture assignments are approximate. The mount samples terrain scattering rules with capped density and follows road ribbons where detected. Crossed planes approximate distant trees. No dynamic terrain shader, wind or camera-facing billboards. |
| Effects | Partial | Effect blueprints can show static mesh particles. No particle simulation, sound or destruction. |
| Lighting | Partial | Visible point lights and spotlights come from the selected layout. Intensity and attenuation are approximate. Local lights use no real-time shadows. |
| Subworlds | Partial | Subworlds with stream events start in their authored AutoLoad state. Toggle the named parent in the editor to enable or disable its geometry, lights, collision and spawns together. Campaign scripts do not run automatically. |
| Water | Partial | Imported surfaces and approximate trigger volumes. No Frostbite water simulation. |
| Multiplayer | Experimental | Each machine needs its own game installation and matching mount. |

## Troubleshooting

- **Battlefield 3 missing from Mounts** — check for an extra ZIP folder or a duplicate `BF3/BF3` folder, then restart s&box.
- **Spawn menu empty** — check that Steam detects Battlefield 3 (app 1238820). Open the Battlefield 3 category and wait for indexing to complete. Look for `BF3 registered` in `sbox/logs/sbox.log`.
- **Rebuild the cache** — close s&box and delete only `%LOCALAPPDATA%\sbox\BF3\archives.cache`. Under Proton this is inside the s&box prefix at `steamapps/compatdata/590830/pfx/drive_c/users/steamuser/AppData/Local/sbox/BF3/`.
- **Uninstall** — close s&box and remove `mounts/BF3/package.local.bf3.dll`. You can also delete the cache file.

## Optional Conquest and Team Deathmatch playtest

The server name includes the GitHub mount page so players can find installation instructions before joining. The launcher reads the repository from the Git origin. Set `BF3_MOUNT_URL` to the public GitHub repository URL when running from a source archive or using a private mirror. Set `HOSTNAME_OVERRIDE` to customize the title before the link.

The host runs stock Sandbox with a separate script. Players need their own installed BF3 content, the matching mount DLL and the map’s DLC. Joining does not install the mount. Press **F2** and enter the s&box console command `connect <server Steam ID>` with the ID printed at startup. Use Sandbox chat to report issues.

On Linux, the launcher reads the Proton installation from Steam and defaults to a project-local Wine prefix. Override these with `BF3_WINE` and `WINEPREFIX` if necessary. Run `Playtest/host.sh <scene-key>` from this checkout. Use the filename from **Battlefield 3 → maps** without the extension. The launcher reads Steam library manifests and stages an isolated server under `.artifacts/host`. It uses the local build or a DLL specified by `BF3_DLL`. Override Steam discovery with `SBOX_ROOT` and `BF3_ROOT` if needed. Restart the server with the same command after updates.

After the first index, start a mode by name with `Playtest/host.sh "Noshahr Canals" tdm`. The launcher looks up the scene in the installed archive metadata. Use `conquest` for a layout with capture points. Set `BF3_JOIN=1` to start the local Steam client automatically after the server reports a successful map load. With auto-join enabled, close the local game first. The launcher updates the local client’s mount when needed, retaining its previous DLL under `.artifacts/previous-client.dll`. Set `BF3_CLIENT_COMPAT` to override Steam’s default compatibility data directory. Other players still need the matching mount installed locally.

TDM uses the layout’s spawn points and awards a point for an enemy player kill. The first team to 100 wins. The next round starts after 15 seconds.

The launcher scans installed Sandbox weapon definitions each time it starts and selects one eligible weapon per inventory slot. With no matches it keeps the default loadout. The script reads objective and team spawn markers from the selected layout. It assigns teams and tracks captures and tickets. Hold an uncontested neutral point for ten seconds to claim it. Deaths and losing the objective majority cost tickets. Outside TDM, maps without objectives or both teams’ spawn points retain Sandbox rules.

## Development and editor tools

The release uses [Rime](https://github.com/ModdersLink/Rime/tree/8d441789cf3144add46c09559549f3b2ee309559) in memory. It ships no BF3 assets or precomputed asset lists.

For the optional source editor project, install Git and the .NET 10 SDK. Run `setup.cmd` or `bash setup.sh` from the repository. Pass the Battlefield 3 directory as the first argument for a secondary Steam library. These developer scripts fetch Rime and generate the editor fixture in `Mount/Assets/bf3_index/`. For live scanning and terrain support in the source editor, build the package with `bash Mount/build.sh --package` before opening the project. The editor reads the embedded scanner from `.artifacts/native/package.local.bf3.dll`. Without that build the source project falls back to the fixture with model placements only. Open `Mount/bf3.sbproj` in the editor and drag or double-click an asset under **Battlefield 3 → prefabs** in an editable scene.

### Editing maps in s&box

In the source project, double-click a scene under **Asset Browser → Battlefield 3 → maps**. The first open waits for archive indexing. Each map opens as an unsaved scene. The viewport uses an enabled camera named for spawn or deployment when available. Otherwise it looks down at a central player spawn. Use **Ctrl+S** to choose a local scene path. Keep the mount enabled to resolve models when reopening the scene.

Select individual placed models in the viewport or hierarchy. Roads and scattered vegetation are grouped into batches. On maps with a terrain streaming tree, select the relevant **Terrain** section and click **Edit Terrain** to sculpt or paint. The editor resamples the full terrain extent onto a grid of up to 8192 × 8192 samples, divides large maps into native 1024 × 1024 terrain sections and blends the two strongest materials per texel. The importer infers each layer’s diffuse texture from BF3 shader combinations, merges layers sharing the same texture, and uses matching normal maps when available. Procedural effects, wetness and shader-only layers are approximate. For packed asphalt textures the importer uses the middle of a matching road texture for color and estimates the crack detail. It falls back to gray when there is no matching road.

On first use, the editor generates local images and native terrain materials in `Mount/Assets/bf3_terrain/`. Keep this Git-ignored folder for saved scenes. Do not distribute the extracted textures.

### Baking lighting

Save the imported editor scene, then open **View → Lighting → Bake lightmap**. Wait for the GPU bake to finish and save again. Keep the scene and its adjacent scene data directory together. The editor retains baked probes and uses original texture coordinates on mounted models. Direct lightmap offsets on these runtime meshes flatten the color textures in the tested engine version, so the editor removes those offsets after a bake. Native s&box models keep their lightmaps. Imported point lights and spotlights stay real-time so they also illuminate mounted models. For an older bake, save the corrected scene and rebake to remove any direct light previously stored in the probe textures.

The saved lighting belongs to that local scene. The multiplayer mount loads its own scene from the archives with real-time lighting. A large bake can take several minutes and use substantial GPU memory.

Maps built from geometry alone have no heightfield. The editor has stalled under Proton with Vulkan during painting and code reloads. Save before editing.

Saving targets s&box only. The project does not rebuild Battlefield 3 bundles or write to the game installation. To test Rime’s in-memory round trip for one placement and one embedded height edit per terrain tree, run `dotnet run --project Tests/Writeback -c Release -- "<BF3 directory>"` from the repository root.

To package the client on Linux with Rime checked out under `.deps/Rime`, run `bash release.sh`. Set `SBOX_ROOT` for a custom s&box location. The script compiles against s&box and writes `.artifacts/dist/sbox-bf3.zip`. Set `BF3_WINE` and `WINEPREFIX` to run the registration test under Wine. Use `bash Mount/build.sh --client` to test the installed DLL.

To inspect a single resource in memory, use its exact catalog name.

```sh
dotnet Probe/bin/Debug/net10.0/Probe.dll decode "$BF3_ROOT" mesh objects/litter_01/litter_01_mesh
dotnet Probe/bin/Debug/net10.0/Probe.dll decode "$BF3_ROOT" texture textures/white
```
