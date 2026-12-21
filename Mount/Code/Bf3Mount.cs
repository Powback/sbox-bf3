using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;

namespace Bf3;

public class Bf3Mount : BaseGameMount
{
    const long App = 1238820;
    public override long? SteamAppId => App;
    public override string Ident => "bf3";
    public override string Title => "Battlefield 3";
    protected virtual BaseFileSystem Cache => FileSystem.Data;

    protected BaseFileSystem GameFiles;
    readonly Dictionary<string,Landscape> landscapes = new();

    public (float X,float Z,float Step,float[] Heights,byte[] Layers,byte[] Weights)[] TerrainTiles(string key)
        => landscapes.TryGetValue(key,out var ground) ? ground.Tiles.Value : null;

    public IEnumerable<int> DecorationGroups(string key)
    {
        if (!landscapes.TryGetValue(key,out var ground)) yield break;
        int count = ground.Tiles.Value.Length;
        for (int group=0; group<ground.GroupCount; group++)
        {
            for (int tile=count*group/ground.GroupCount; tile<count*(group+1)/ground.GroupCount; tile++)
            {
                if (!ground.Plants.TryGetValue(tile,out var batches) ||
                    !batches.Any(b => b.Name.StartsWith("road/") || HasSurface(b.Name))) continue;
                yield return group;
                break;
            }
        }
    }
    internal void Warn(string message) => Log.Warning(message);

    string configuredRoot = null;

    System.IO.Stream OpenArchive(string relative)
    {
#if BF3_CLIENT
        if (configuredRoot != null)
        {
            var path = System.IO.Path.GetFullPath(relative, configuredRoot);
            if (!path.StartsWith(configuredRoot, StringComparison.OrdinalIgnoreCase))
                throw new System.IO.IOException("Archive outside configured game directory");
            return System.IO.File.OpenRead(path);
        }
#endif
        return GameFiles.OpenRead(relative);
    }

#if BF3_CLIENT
    Task<string[]> indexing;

    void StartIndexing()
    {
        var root = GameRoot;
        indexing = Task.Run(() => ArchiveCache.Read(root, message => Log.Info(message)));
    }
#endif

    protected override void Initialize(InitializeContext context)
    {
#if BF3_CLIENT
        var root = Environment.GetEnvironmentVariable("BF3_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            if (!System.IO.Path.IsPathFullyQualified(root) || !System.IO.File.Exists(System.IO.Path.Combine(root, "Data/layout.toc")))
            {
                context.AddError("BF3_GAME_DIR must point to a Battlefield 3 installation containing Data/layout.toc.");
                return;
            }
            configuredRoot = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root)) + System.IO.Path.DirectorySeparatorChar;
            IsInstalled = true;
            StartIndexing();
            Log.Info("BF3 detected configured game directory.");
            return;
        }
#endif
        if (!context.IsAppInstalled(App))
        {
            context.AddError("Battlefield 3 is not installed via Steam.");
            return;
        }
        var game = GameFiles = context.GetFileSystem(App);
        if (game == null || !game.FileExists("Data/layout.toc"))
        {
            context.AddError("Battlefield 3 Data/layout.toc is unavailable.");
            return;
        }
        IsInstalled = true;
        Log.Info("BF3 detected Steam install and Data/layout.toc.");
#if BF3_CLIENT
        StartIndexing();
#else
        _ = PrepareCatalog();
#endif
    }

    async Task PrepareCatalog()
    {
        try
        {
            // Mount registration completes after Initialize returns.
            await Task.Delay(1250);
            if (Game.Ident != "local.bf3" || Sandbox.Mounting.Directory.Get(Ident) != this) return;
            var active = await Sandbox.Mounting.Directory.Mount(Ident);
            if (active != null)
                Log.Info($"BF3 registered {active.Resources.Count} entries. First record {active.Resources.FirstOrDefault()?.Path}");
        }
        catch (Exception ex) { Log.Warning($"BF3 initialization failed: {ex.Message}"); }
    }

    protected virtual BaseFileSystem CatalogFiles => FileSystem.Mounted;
    const string CatalogPath = "bf3_index/catalog.txt";

    [ConCmd("bf3_find")]
    public static void Find(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        if (Sandbox.Mounting.Directory.Get("bf3") is not Bf3Mount source) return;
        var results = source.Resources.Where(r => r.Path.Contains(query, StringComparison.OrdinalIgnoreCase));
        int total = 0;
        foreach (var record in results)
        {
            if (++total <= 30) source.Log.Info(record is LiveAsset info ? info.Description : record.Path);
        }
        source.Log.Info($"BF3 found {total} matching records, showing up to 30.");
    }

#if !BF3_CLIENT
    static Func<string,Action<string>,string[]> EditorIndex;
    public bool WaitingForArchives => EditorIndex != null && !archiveCatalog;
    bool archiveCatalog;
    internal static Func<string,string,Action<int,string,float[],int[]>,(float,float,float,float[],byte[],byte[])[]> EditorTerrain;

    readonly Dictionary<string,LevelScene> editorScenes = new();
    readonly Dictionary<string,Transform> deploymentViews = new();
    public bool TryDeploymentView(string key, out Transform pose) => deploymentViews.TryGetValue(key,out pose);
    public string LayerPath(string key, int layer) => landscapes[key].PathFor(layer);
    public (int Width,int Height,byte[] Pixels) TerrainImage(string path) => ReadGround(path,1024,true);

    public Task<Action> PrepareEditable(string key) => editorScenes[key].PrepareEditable();
    public string EditorRoot => GameRoot;

    public static void SetEditorReader(Func<string,Action<string>,string[]> index,
        Func<string,string,Action<int,string,float[],int[]>,(float,float,float,float[],byte[],byte[])[]> terrain)
    {
        EditorIndex = index;
        EditorTerrain = terrain;
    }
#endif
    protected virtual string GameRoot => configuredRoot ?? System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(
        GameFiles.GetFullPath("Data/layout.toc")));

    protected override Task Mount(MountContext context)
    {
        try
        {
#if BF3_CLIENT
            // MountContext is a ref struct. Register before returning from this call.
            var pending = System.Threading.Interlocked.Exchange(ref indexing, null);
            var index = pending != null ? pending.GetAwaiter().GetResult()
                : ArchiveCache.Read(GameRoot, message => Log.Info(message));
            RegisterCatalog(context, index[0], index[1]);
#else
            if (EditorIndex != null)
            {
                var root = GameRoot;
                var read = EditorIndex;
                var index = read(root, message => Log.Info(message));
                RegisterCatalog(context,index[0],index[1]);
                archiveCatalog=true;
            }
            else
            {
                var files = CatalogFiles;
                const string bindings = "bf3_index/bindings.txt";
                if (files?.FileExists(CatalogPath) == true)
                    RegisterCatalog(context, files.ReadAllText(CatalogPath), files.FileExists(bindings) ? files.ReadAllText(bindings) : "");
                else Log.Warning("Missing local BF3 index. Run the catalog command from the project root.");
            }
#endif
        }
        catch (Exception ex) { Log.Warning($"BF3 catalog unavailable: {ex.Message}"); }
        try { RegisterCache(context); }
        catch (Exception ex) { Log.Warning($"BF3 cache unavailable: {ex.Message}"); }
        IsMounted = true;
        return Task.CompletedTask;
    }

    readonly Dictionary<string,string[]> surfaceRows = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> normals = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Vector3> tints = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,float> tiling = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,float> roughness = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Texture> normalTextures = new(StringComparer.OrdinalIgnoreCase);

    internal (int Width,int Height,byte[] Pixels) ReadGround(string path,int limit,bool sourceNormals=false)
    {
        var image = ReadSurface(path,limit,sourceNormals);
        if (image.Pixels != null && path.Contains("asphalt") && !path.EndsWith("_n"))
        {
            var folder = path[..(path.LastIndexOf('/')+1)];
            var ribbon = surfaceRows.Keys.FirstOrDefault(p => p.StartsWith(folder) && p.Contains("_road_")
                && p.EndsWith("_d") && !p.Contains("dirt") && p != path);
            var road = ribbon == null ? default : ReadSurface(ribbon,limit);
            SurfacePixels.Asphalt(image.Pixels,image.Width,road.Pixels,road.Width);
        }
        return image;
    }

    internal (int Width,int Height,byte[] Pixels) ReadSurface(string path, int limit, bool sourceNormals = false)
    {
        if (!surfaceRows.TryGetValue(path,out var row)) return default;
        var info = row[7].Split(',');
        int w = int.Parse(info[0]), h = int.Parse(info[1]), levels = int.Parse(info[2]);
        if (w is < 1 or > 16384 || h is < 1 or > 16384 || levels > 15) return default;
        using var stream = OpenArchive(row[3]);
        var bytes = Chunk.Read(stream,long.Parse(row[4]),int.Parse(row[5]),bool.Parse(row[6]));
        int offset = 0;
        int Size() => ((w+3)/4)*((h+3)/4)*(info[3] is "DXT1" or "NormalDXT1" ? 8 : 16);
        while (levels-- > 1 && Math.Max(w,h) > limit)
        {
            offset += Size();
            w = Math.Max(1,w/2);
            h = Math.Max(1,h/2);
        }
        if (Math.Max(w,h) > limit) return default;
        return (w,h,SurfacePixels.Decode(bytes.AsSpan(offset,Size()),w,h,info[3],sourceNormals));
    }

    internal static Texture Mipped(int w, int h, byte[] pixels)
    {
        var levels = SurfacePixels.Mips(w,h,pixels);
        return Texture.Create(w,h,ImageFormat.RGBA8888).WithStaticUsage().WithMipSource(levels.Count,request =>
        {
            foreach (var mip in request) levels[mip.Level].AsSpan().CopyTo(mip.Data);
        }).Finish();
    }

    void ApplyNormal(Material material,string key,string variant,string path)
    {
        string map = null;
        if (variant != null) normals.TryGetValue(variant,out map);
        if (map == null && (path.EndsWith("_d") || path.EndsWith("_c")))
        {
            string paired = path[..^2] + "_n";
            if (variant == null) normals.TryGetValue(key,out map);
            if (map == null && surfaceRows.TryGetValue(paired,out var row) && row[7].Contains(",NormalDX")) map = paired;
        }
        if (map == null) normals.TryGetValue(key,out map);
        if (map == null) return;
        if (!normalTextures.TryGetValue(map,out var texture))
        {
            try
            {
                var (w,h,pixels) = ReadSurface(map,512);
                if (pixels != null)
                    texture = Mipped(w,h,pixels);
            }
            catch (Exception ex) { Warn($"BF3 normal {map}: {ex.Message}"); }
            normalTextures[map] = texture;
        }
        if (texture != null) material.Set("g_tNormal",texture);
    }

    readonly Dictionary<string,string> colors = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> props = new(StringComparer.OrdinalIgnoreCase);
    public string PrefabModel(string path) => props.TryGetValue(path, out var model) ? model : null;

    internal bool HasSurface(string name) => colors.ContainsKey(name + "/0");

    internal Material Surface(string name, string slot, string variant = null, bool foliage = false)
    {
        string key = name + "/" + slot;
        string path = null;
        if (variant != null && colors.TryGetValue(variant + "/" + slot, out path)) name = variant;
        if (path != null || colors.TryGetValue(name + "/" + slot, out path))
        {
            try
            {
                var texture = Texture.Load($"mount://bf3/textures/{path}.vtex");
                if (texture != null && texture.Width > 0)
                {
                    var material = Standard($"bf3/{variant ?? name}/{slot}", texture);
                    ApplyNormal(material,key,variant == null ? null : variant + "/" + slot,path);
                    if ((variant != null && tints.TryGetValue(variant + "/" + slot,out var tint)) || tints.TryGetValue(key,out tint))
                        material.Set("g_vColorTint",tint);
                    if (tiling.TryGetValue(key,out float scale)) material.Set("g_vTexCoordScale",new Vector2(scale,scale));
                    if (path.EndsWith("_d") || path.EndsWith("_c"))
                    {
                        string ao = path[..^2] + "_ao";
                        if (surfaceRows.TryGetValue(ao,out var mask) && mask[7].Contains(",DXT"))
                        {
                            var occlusion = Texture.Load($"mount://bf3/textures/{ao}.vtex");
                            if (occlusion != null && occlusion.Width > 0) material.Set("g_tAmbientOcclusion",occlusion);
                        }
                    }
                    if (roughness.TryGetValue(key,out var value))
                        material.Set("g_flRoughnessScaleFactor", (float)(Math.Log(value)/Math.Log(190.0/255)));
                    if (path.EndsWith("/chickenwire_d") || path.Contains("/tree_") || path.Contains("backdroptrees") || ((path.Contains("/vegetation/") || path.Contains("/meshscatteringtypes/") ||
                        path.Contains("/undergrowth/") || foliage || path.Contains("_tree")) &&
                        (path.Contains("atlas") || path.Contains("grass") || path.Contains("plant") ||
                         path.Contains("flower") || path.Contains("billboardtree") || (foliage && path.Contains("leaf")))))
                    {
                        material.SetFeature("F_ALPHA_TEST", 1);
                        material.SetFeature("F_RENDER_BACKFACES", 1);
                        material.Set("g_flAlphaTestReference", 0.42f);
                        if (!path.EndsWith("/chickenwire_d"))
                        {
                            material.SetFeature("F_TRANSMISSIVE_BACKFACE_NDOTL",1);
                            material.Set("g_tTransmissiveColor",texture);
                        }
                    }
                    return material;
                }
            }
            catch (Exception ex) { Log.Warning($"BF3 material {name} slot {slot}: {ex.Message}"); }
        }
        return Neutral();
    }

    Texture flatNormal;
    internal Material Standard(string name, Texture color)
    {
        // standard.shader reads AO and packed normal/roughness even for color-only meshes.
        // RG 128/128 decodes to the tangent-space +Z axis. B controls roughness.
        flatNormal ??= Texture.Create(1, 1, ImageFormat.RGBA8888)
            .WithData(new byte[] { 128, 128, 190, 255 }).Finish();
        var material = Material.Create(name, "shaders/standard.shader");
        material.Set("g_tColor", color);
        material.Set("g_tNormal", flatNormal);
        material.Set("g_tAmbientOcclusion", Texture.White);
        return material;
    }

    Material neutral;
    Material Neutral()
    {
        if (neutral != null) return neutral;
        var gray = Texture.Create(1, 1, ImageFormat.RGBA8888).WithData(new byte[] { 155, 155, 155, 255 }).Finish();
        neutral = Standard("bf3_unmapped", gray);
        return neutral;
    }

    void RegisterBindings(MountContext context, HashSet<string> seen, string bindings, Dictionary<string,string[]> models)
    {
        colors.Clear();
        normalTextures.Clear();
        normals.Clear();
        roughness.Clear();
        tints.Clear();
        tiling.Clear();
        props.Clear();
        var groups = new Dictionary<string,List<Placement>>();
#if !BF3_CLIENT
        editorScenes.Clear();
        deploymentViews.Clear();
#endif
        landscapes.Clear();
        var scenes = new Dictionary<string,List<Placement>>();
        var tdmLayouts = new Dictionary<string,string>();
        var levels = new Dictionary<string,(string Title,bool Terrain)>();
        var layers = new Dictionary<string,List<Subworld>>();
        var starts = new Dictionary<string,List<(Transform Pose,int Team,int Layer)>>();
        var lights = new Dictionary<string,List<LevelLight>>();
        var objectives = new Dictionary<string,List<(Transform Pose,int Layer)>>();
        var aliases = new Dictionary<string,string>();
        var variants = new HashSet<string>();
        var roadColors = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var water = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var palettes = new Dictionary<string,Dictionary<int,string>>(StringComparer.OrdinalIgnoreCase);
        var rows = bindings.Split('\n');
        // Bindings are sorted lexically. Resolve parents in numeric order
        // before reading any geometry, light, or spawn referencing them.
        foreach (var f in rows.Where(r=>r.StartsWith("subworld\t",StringComparison.Ordinal))
            .Select(r=>r.TrimEnd('\r').Split('\t')).Where(f=>f.Length==6)
            .OrderBy(f=>int.TryParse(f[2],out var id) ? id : 0))
        {
            if (!layers.TryGetValue(f[1],out var groupsForLevel)) layers[f[1]]=groupsForLevel=new();
            if (int.TryParse(f[2],out var id) && id==groupsForLevel.Count+1 &&
                int.TryParse(f[3],out var parent) && parent>=0 && parent<id)
                groupsForLevel.Add(new(f[5],parent,f[4]=="1"));
        }
        foreach (var line in rows)
        {
            if (!line.StartsWith("variant\t") && !line.StartsWith("normal\t") && !line.StartsWith("roughness\t") &&
                !line.StartsWith("tiling\t") && !line.StartsWith("tint\t")) continue;
            var f = line.TrimEnd('\r').Split('\t');
            if (f.Length < 4 || !models.ContainsKey(f[1])) continue;
            static bool Number(string text,out float number) => float.TryParse(text,System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out number) && float.IsFinite(number);
            if (f[0] == "tint" && f.Length is 6 or 7 && Number(f[3],out float r) && Number(f[4],out float g) && Number(f[5],out float b))
            {
                // The standard shader converts its tint from sRGB to linear.
                string target = f[1];
                if (f.Length == 7 && uint.TryParse(f[6],out var tintHash))
                {
                    target = $"variants/{tintHash}/{f[1]}";
                    variants.Add(target);
                }
                tints[target+"/"+f[2]] = new Vector3(MathF.Pow(r,1/2.2f),MathF.Pow(g,1/2.2f),MathF.Pow(b,1/2.2f));
                continue;
            }
            if (f[0] == "tiling" && Number(f[3],out float scale))
            {
                tiling[f[1]+"/"+f[2]] = scale;
                continue;
            }
            if (f[0] == "roughness")
            {
                if (Number(f[3],out float value)
                    && value > 0 && value <= 1) roughness[f[1] + "/" + f[2]] = value;
                continue;
            }
            if (f.Length != 5 || !uint.TryParse(f[4],out var hash)) continue;
            string alias = hash == 0 ? f[1] : $"variants/{hash}/{f[1]}";
            if (f[0] == "normal")
            {
                if (!surfaceRows.TryGetValue(f[3],out var normal) || !normal[7].Contains(",NormalDX")) continue;
                normals[alias + "/" + f[2]] = f[3];
            }
            else
            {
                if (!seen.Contains("textures/" + f[3])) continue;
                colors[alias + "/" + f[2]] = f[3];
            }
            if (hash != 0) variants.Add(alias);
        }
        foreach (var line in rows)
        {
            var f = line.TrimEnd('\r').Split('\t');
            if (f.Length == 4 && (f[0] is "color" or "shader" or "fallback") && seen.Contains("textures/" + f[3]))
                colors[f[1] + "/" + f[2]] = f[3];
            if (f.Length < 3 || f[1].Split('/').Any(s => s is "" or "." or "..") ||
                f[1].Any(c => char.IsControl(c) || ":*?<>|\\".Contains(c))) continue;
            if (f[0]=="road" && surfaceRows.ContainsKey(f[2])) roadColors[f[1]]=f[2];
            if (f[0]=="water") water.Add(f[1]);
            if (f[0]=="ground" && f.Length == 4 && byte.TryParse(f[2],out var layer) && surfaceRows.ContainsKey(f[3]))
            {
                if (!palettes.TryGetValue(f[1],out var palette)) palettes[f[1]]=palette=new();
                palette[layer]=f[3];
            }
            if (f[0]=="layout" && f.Length==4 && f[3]=="tdm") tdmLayouts[f[1]]=f[2];
            if (f[0]=="level" && f.Length == 4) levels[f[1]] = (f[2], f[3] == "1");
#if !BF3_CLIENT
            if (f[0]=="camera" && Placement.TryRead("",f[2],out var camera))
                deploymentViews.TryAdd(f[1],camera.Pose);
#endif
            int subworldId=0;
            if (f[0] is "scene" or "spawn" or "objective" or "light" && f[^1].StartsWith("@"))
            {
                if (!int.TryParse(f[^1][1..],out subworldId) || subworldId<=0 ||
                    !layers.TryGetValue(f[1],out var roots) || subworldId>roots.Count) continue;
                f=f[..^1];
            }
            if (f.Length==4 && f[0]=="light" && LevelLight.TryRead(f[2],f[3],out var source))
            {
                if (!lights.TryGetValue(f[1],out var fixtures)) lights[f[1]]=fixtures=new();
                fixtures.Add(source with { Layer=subworldId });
                continue;
            }
            if (f[0]=="objective" && Placement.TryRead("",f[2],out var goal))
            {
                if (!objectives.TryGetValue(f[1],out var listOfGoals)) objectives[f[1]]=listOfGoals=new();
                listOfGoals.Add((goal.Pose,subworldId));
            }
            if (f[0]=="spawn" && Placement.TryRead("",f[2],out var point))
            {
                if (!starts.TryGetValue(f[1],out var spawnList)) starts[f[1]]=spawnList=new();
                spawnList.Add((point.Pose,f.Length>3 && int.TryParse(f[3],out int team) ? team : 0,subworldId));
            }
            if (!models.ContainsKey(f[2])) continue;
            if (f[0]=="prop") RegisterPrefab(context,f[1],f[2],null);
            if (f.Length<4 || f[0] is not ("scene" or "part") || !Placement.TryRead(f[2],f[3],out var placement)) continue;
            if (f[0] == "scene" && f.Length == 5)
            {
                string alias = $"variants/{f[4]}/{f[2]}";
                if (variants.Contains(alias))
                {
                    aliases[alias] = f[2];
                    placement = placement with { ModelName = alias };
                }
            }
            var collection=f[0]=="scene" ? scenes : groups;
            if (!collection.TryGetValue(f[1],out var list)) collection[f[1]]=list=new();
            list.Add(placement with { Layer=subworldId });
        }
        foreach (var group in groups)
            RegisterPrefab(context,group.Key,group.Value[0].ModelName,group.Value);
        var worldModels=new HashSet<string>();
        foreach (var scene in scenes)
        {
            var (title,terrain) = levels.GetValueOrDefault(scene.Key,(scene.Key,false));
            var subworlds=layers.GetValueOrDefault(scene.Key);
            bool InitiallyActive(int id)
            {
                while (id>0)
                {
                    var group=subworlds[id-1];
                    if (!group.AutoLoad) return false;
                    id=group.Parent;
                }
                return true;
            }
            if (!starts.TryGetValue(scene.Key,out var points)) points=new();
            if (!points.Any(p=>InitiallyActive(p.Layer)))
            {
                // Campaign maps may have no multiplayer spawn entities. Start above a central placement.
                var visible=scene.Value.Where(p=>InitiallyActive(p.Layer)).ToList();
                if (visible.Count==0) visible=scene.Value;
                var center = visible.Aggregate(Vector3.Zero,(sum,p) => sum + p.Pose.Position) / visible.Count;
                var nearest = visible.OrderBy(p => (p.Pose.Position-center).LengthSquared).First();
                points.Add((new Transform(nearest.Pose.Position + Vector3.Up * 128,Rotation.Identity),0,0));
            }
            foreach (var part in scene.Value)
            {
                if (!worldModels.Add(part.ModelName)) continue;
                var row=models[aliases.TryGetValue(part.ModelName, out var original) ? original : part.ModelName];
                context.Add(ResourceType.Model,"world/"+part.ModelName,new LiveAsset(OpenArchive,row,true,long.Parse(row[1]),true,original == null ? null : part.ModelName));
            }
#if !BF3_CLIENT
            terrain &= EditorTerrain != null;
#endif
            Landscape ground = null;
            var tdm=tdmLayouts.TryGetValue(scene.Key,out var baseKey);
            var terrainKey=tdm ? baseKey : scene.Key;
            bool hasWater = water.Contains(terrainKey);
#if !BF3_CLIENT
            hasWater &= EditorTerrain != null;
#endif
            if (terrain || hasWater)
            {
                palettes.TryGetValue(terrainKey,out var palette);
                ground = new Landscape(GameRoot,terrainKey,roadColors,palette);
                landscapes[scene.Key] = ground;
                if (hasWater) context.Add(ResourceType.Model,$"water/{scene.Key}",new WaterModel(ground));
                for (int i=0;terrain && i<Landscape.Groups;i++)
                {
                    context.Add(ResourceType.Model,$"terrain/{scene.Key}/{i}",new GroundModel(ground,i));
                    context.Add(ResourceType.Model,$"decorations/{scene.Key}/{i}",new GroundModel(ground,i,true));
                }
            }
            var level = new LevelScene(scene.Key,scene.Value,points,title,ground,hasWater,objectives.GetValueOrDefault(scene.Key),lights.GetValueOrDefault(scene.Key),layers.GetValueOrDefault(scene.Key),tdm);
#if !BF3_CLIENT
            editorScenes[scene.Key] = level;
#endif
            context.Add(ResourceType.Scene,"maps/"+scene.Key,level);
            Log.Info($"BF3 {scene.Key} registered {scene.Value.Count} placements and {points.Count} spawn points, terrain={terrain}.");
        }
        Log.Info($"BF3 registered {colors.Count} color bindings and {props.Count} prefabs in Q > Entities > Games > Battlefield 3.");
    }

    void RegisterPrefab(MountContext context,string name,string model,List<Placement> parts)
    {
        var path="prefabs/"+name;
        if (!props.TryAdd($"mount://bf3/{path}.prefab",$"mount://bf3/models/{model}.vmdl")) return;
        var loader=new PropPrefab(model,name.Split('/').Last().Replace('_',' '),parts);
        loader.Tags.Add("item");
        context.Add(ResourceType.PrefabFile,path,loader);
    }

    void RegisterCatalog(MountContext context, string text, string bindings)
    {
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var models=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
        surfaceRows.Clear();
        int meshes = 0, textures = 0, rejected = 0;
        foreach (var row in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = row.TrimEnd('\r').Split('\t');
            if (fields.Length != 8 || fields[0] is not ("MeshSet" or "DxTexture") ||
                !long.TryParse(fields[1], out var size) || size < 0 ||
                fields[2].Any(c => char.IsControl(c) || ":*?<>|\\".Contains(c)) ||
                fields[2].Split('/').Any(segment => segment is "" or "." or ".."))
            {
                rejected++;
                continue;
            }
            bool model = fields[0] == "MeshSet";
            var path = (model ? "models/" : "textures/") + fields[2];
            if (!model && fields[7].Split(',') is [_,_,_, "DXT1" or "DXT5" or "NormalDXN" or "NormalDXT1",_]
                && LiveAsset.Supports(fields,true)) surfaceRows.TryAdd(fields[2],fields);
            if (!LiveAsset.Supports(fields, model)) { rejected++; continue; }
            if (!seen.Add(path)) { rejected++; continue; }
            if (model) models.Add(fields[2],fields);
            context.Add(model ? ResourceType.Model : ResourceType.Texture, path, new LiveAsset(OpenArchive, fields, model, size));
            if (fields[0] == "MeshSet") meshes++; else textures++;
        }
        RegisterBindings(context, seen, bindings, models);
        Log.Info($"BF3 live assets: {meshes} meshes, {textures} textures, {rejected} skipped.");
    }

    void RegisterCache(MountContext context)
    {
        var cache = Cache;
        const string manifest = "bf3/manifest.txt";
        if (cache == null || !cache.FileExists(manifest))
        {
            return;
        }
        foreach (var entry in cache.ReadAllText(manifest).Split('\n').Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (entry.Length == 0) continue;
            if (!entry.StartsWith("textures/", StringComparison.Ordinal) ||
                !entry.EndsWith(".dds", StringComparison.Ordinal) ||
                entry.Split('/').Any(p => p.Length == 0 || p.StartsWith(".")) ||
                entry.Any(c => !(char.IsAsciiLetterOrDigit(c) || "/._-".Contains(c))))
            {
                Log.Warning($"BF3 invalid relative texture path: {entry}");
                continue;
            }
            if (!cache.FileExists("bf3/" + entry))
            {
                Log.Warning($"BF3 missing cache file: {entry}");
                continue;
            }
            context.Add(ResourceType.Texture, entry, new DdsLoader(cache, entry));
        }
    }

    sealed class DdsLoader(BaseFileSystem cache, string path) : ResourceLoader<Bf3Mount>
    {
        protected override object Load()
        {
            try
            {
                var image = Dds.Parse(cache.ReadAllBytes("bf3/" + path));
                return Texture.Create(image.Width, image.Height, image.Format)
                    .WithMips(image.Levels).WithData(image.Blocks).Finish();
            }
            catch (Exception ex)
            {
                Host.Log.Warning($"BF3 {path}: {ex.Message}");
                return null;
            }
        }
    }
}
