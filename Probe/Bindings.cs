using RimeLib.Content.Mounting;
using RimeLib.Serialization.Frostbite2_0;
using RimeLib.Frostbite.Core;

static class Bindings
{
    // BF3 compiles a shader per layer combination. A texture that appears when
    // one layer is added is better evidence than an input shared by every pass.
    static void TerrainBindings(IEngineMounter reader, List<string> lines, Dictionary<string,HashSet<string>> shaders)
    {
        // DLC shader folders can use a different name from the level superbundle.
        var keys = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name,res) in reader.GetResources().Where(r => r.Key.EndsWith(".streamingtree")))
        {
            var bundle = res.FirstVariant.GetContainedSuperbundle().Split('/');
            var folder = name.Split('/');
            if (bundle.Length >= 3 && folder.Length >= 2) keys[folder[1]]=bundle[2].ToLowerInvariant();
        }
        foreach (var group in shaders.Where(p => p.Key.StartsWith("levels/",StringComparison.OrdinalIgnoreCase)
            && (p.Key.Contains("__2d__") || p.Key.Contains("__3d__"))).GroupBy(p => p.Key.Split('/')[1].ToLowerInvariant()))
        {
            if (!keys.TryGetValue(group.Key,out var key)) continue;
            // Wet terrain shaders may bind a packed puddle mask with a diffuse
            // suffix. Recover the base color from the paired normal in that pass.
            var inputs = group.SelectMany(p=>p.Value).ToHashSet(StringComparer.Ordinal);
            string[] Colors(HashSet<string> textures)
            {
                var colors = textures.Where(v => (v.EndsWith("_d") || v.EndsWith("_c") || v.Contains("_d_xp"))
                    && !v.Contains("noise") && !v.Contains("distance_") && !v.Contains("puddle")).ToArray();
                if (colors.Length>0 || !textures.Any(v=>v.Contains("puddle"))) return colors;
                return textures.Where(v=>v.EndsWith("_n"))
                    .SelectMany(v=>new[]{v[..^1]+"c",v[..^1]+"d"}).Where(inputs.Contains).Distinct().ToArray();
            }
            var draws = group.Select(p => (
                Layers: System.Text.RegularExpressions.Regex.Matches(p.Key, @"_(\d+)M[VD]").Select(m => int.Parse(m.Groups[1].Value)).ToArray(),
                Colors: Colors(p.Value)
            )).Where(d => d.Layers.Length > 0 && d.Colors.Length > 0).ToArray();
            foreach (var layer in draws.SelectMany(d => d.Layers).Distinct())
            {
                var with = draws.Where(d => d.Layers.Contains(layer)).ToArray();
                var without = draws.Except(with).ToArray();
                double Score(string path) =>
                    with.Count(d => d.Colors.Contains(path))/(double)with.Length -
                    without.Count(d => d.Colors.Contains(path))/(double)Math.Max(1,without.Length) +
                    (with.Any(d => d.Layers.Length == 1 && d.Colors.Length == 1 && d.Colors[0] == path) ? 2 : 0);
                var color = with.SelectMany(d => d.Colors).Distinct().OrderByDescending(Score)
                    .ThenBy(p => p,StringComparer.Ordinal).First();
                if (layer == 0 || Score(color) > 0.05)
                    lines.Add($"ground\t{key}\t{layer}\t{color}");
            }
        }
    }

    static int Rank(string name) => name.ToLowerInvariant() switch
    {
        "diffuse" => 0,
        "maindiffuse" or "maintexture" or "albedo" or "basecolor" => 1,
        "color" or "diffusetexture" or "diffuse1" => 2,
        "tilediffuse" or "texture" or "diffuseatlas" or "diffuseleaves" => 3,
        "detaildiffuse" or "detailtexture" => 4,
        _ => 100
    };

    // Shader constants include masks and normals as well as diffuse maps.
    // Use the shader's own candidates only, preferring an unambiguous base layer.
    static string ShaderColor(string shader, Dictionary<string,HashSet<string>> shaders)
    {
        if (!shaders.TryGetValue(shader, out var candidates)) return null;
        // These rock shaders combine an RGB blend mask with a tiling cliff
        // texture. The _d input on its own would expose the mask colours.
        const string cliff = "textures/terrain/rock/cliffface_t01v01_c";
        if (shader.StartsWith("objects/rocks_01/",StringComparison.OrdinalIgnoreCase) && candidates.Contains(cliff))
            return cliff;
        // The original fence blends two wire textures. Use the main wire grid for cutout coverage.
        const string wire = "objects/fencemetalbarbwire_01/chickenwire_d";
        if (shader.Equals("objects/fencemetalbarbwire_02/fencemetalbarbwire_02_ss",StringComparison.OrdinalIgnoreCase) &&
            candidates.Contains(wire)) return wire;
        const string plaster = "architecture/texturesshared/plasterbare02_d";
        if (shader.Equals("architecture/storeroom_01/plastershader_01_destrvolume",StringComparison.OrdinalIgnoreCase) &&
            candidates.Contains(plaster)) return plaster;
        var colors = candidates.Where(path =>
        {
            var file = path.Split('/').Last();
            return (file.EndsWith("_d") || file.EndsWith("-d") || file.EndsWith("_c") ||
                    file.EndsWith("_diffuse") || file.EndsWith("_color") || file.EndsWith("_albedo")) &&
                   !file.Contains("mask") && !file.Contains("normalmap") && !file.Contains("checker");
        }).ToArray();
        if (colors.Length == 1) return colors[0];
        var primary = colors.Where(path =>
        {
            var file = path.Split('/').Last();
            return !file.Contains("tile") && !file.Contains("detail") && !file.Contains("decal") &&
                !file.Contains("dirt") && !file.Contains("burn") && !file.Contains("wreck") &&
                !file.Contains("damage") && !file.Contains("crack") && !file.Contains("grunge");
        }).ToArray();
        if (primary.Length == 1) return primary[0];
        // Prefer the base asset over a second diffuse input for fabric,
        // exposed concrete or other layers. Leave ties unresolved.
        var parts = shader.ToLowerInvariant().Split('/');
        if (parts.Length < 2) return null;
        string folder = parts[^2], surface = parts[^1];
        var matches = primary.Where(path =>
        {
            var file = path.Split('/').Last();
            var stem = file[..file.LastIndexOfAny(new[] { '_', '-' })];
            return stem == folder || stem == surface || surface == "ss_" + stem ||
                (folder.Length >= 6 && stem.StartsWith(folder + "_", StringComparison.Ordinal));
        }).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public static void Write(IEngineMounter reader, string dir, Dictionary<string,HashSet<string>> shaders = null)
    {
        var lines = Read(reader,shaders);
        var file = Path.Combine(dir,"bindings.txt");
        File.WriteAllLines(file+".tmp",lines);
        File.Move(file+".tmp",file,true);
    }

    public static List<string> Read(IEngineMounter reader, Dictionary<string,HashSet<string>> shaders = null)
    {
        shaders ??= ShaderIndex.Read(reader);
        var converter = new PartitionConverter();
        var rules = new MeshVariationRules();
        var textures = new Dictionary<(GUID, RimeLib.Serialization.DataContainerId), (uint variation, int rank, string texture)>();
        var tintCache = new Dictionary<GUID,Dictionary<RimeLib.Serialization.DataContainerId,string>>();
        var overrides = new Dictionary<(GUID, RimeLib.Serialization.DataContainerId), Dictionary<uint,string>>();
        var normals = new Dictionary<(GUID, RimeLib.Serialization.DataContainerId),Dictionary<uint,string>>();
        var variants = new Dictionary<(GUID, RimeLib.Serialization.DataContainerId), Dictionary<uint,(int rank,string texture)>>();
        int errors = 0, databases = 0;
        void Failed(string name, Exception ex)
        {
            if (++errors <= 4) Console.Error.WriteLine($"{name}: {ex.Message}");
        }
        foreach (var (name, partition) in reader.GetPartitions().OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            if (!name.Contains("meshvariationdb",StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var db = converter.FromPartitionObject(name, partition.Variants.FirstOrDefault(v=>v.GetContainedBundle()!=null) ?? partition.FirstVariant);
                databases++;
                foreach (var (mesh, variation, entry) in rules.ReadEntries(db))
                foreach (var mat in rules.GetMaterials(entry))
                {
                    var key = (mesh.PartitionGuid, mat.Material.InstanceId);
                    var reference = mat.MaterialVariation;
                    if (variation != 0 && !reference.IsNull())
                    {
                        var id = reference.PartitionGuid;
                        if (!tintCache.TryGetValue(id,out var values))
                        {
                            tintCache[id] = values = new();
                            if (reader.TryGetPartitionByGuid(id,out var assetName,out var assetPart))
                            {
                                try
                                {
                                    var asset = converter.FromPartitionObject(assetName,assetPart.FirstVariant);
                                    foreach (var option in asset.Instances.OfType<fb.MeshMaterialVariation>())
                                    foreach (var param in option.Shader.VectorParameters)
                                    {
                                        if (param.ParameterName.ToLowerInvariant() is not ("basecolor" or "detaildiffusetint" or "colortint" or "maincolor")) continue;
                                        var v = param.Value;
                                        if (v.x is >= 0 and <= 1 && v.y is >= 0 and <= 1 && v.z is >= 0 and <= 1)
                                            values.TryAdd(option.InstanceId,FormattableString.Invariant($"{v.x}\t{v.y}\t{v.z}"));
                                    }
                                }
                                catch (Exception ex) { Failed(assetName,ex); }
                            }
                        }
                        if (values.TryGetValue(reference.InstanceId,out var rgb))
                        {
                            if (!overrides.TryGetValue(key,out var options)) overrides[key] = options = new();
                            options[variation] = rgb;
                        }
                    }
                    foreach (var (parameter, texture) in mat.Textures)
                    {
                        if (parameter.ToLowerInvariant() is "normal" or "normalmap" or "mainnormal" or "normaltexture" or "normal1" or "normalatlas" or "detailnormal" or "tilenormal")
                        {
                            if (!texture.IsNull() && reader.TryGetPartitionByGuid(texture.PartitionGuid,out var normal,out _))
                            {
                                if (!normals.TryGetValue(key,out var maps)) normals[key] = maps = new();
                                maps.TryAdd(variation,normal.ToLowerInvariant());
                            }
                            continue;
                        }
                        int rank = Rank(parameter);
                        if (rank == 100 || texture.IsNull()) continue;
                        if (!reader.TryGetPartitionByGuid(texture.PartitionGuid, out var path, out _)) continue;
                        path = path.ToLowerInvariant();
                        if (variation != 0)
                        {
                            if (!variants.TryGetValue(key, out var options)) variants[key] = options = new();
                            if (!options.TryGetValue(variation, out var choice) || choice.rank > rank)
                                options[variation] = (rank,path);
                        }
                        if (!textures.TryGetValue(key, out var old) || old.variation > variation ||
                            (old.variation == variation && old.rank > rank))
                            textures[key] = (variation,rank,path);
                    }
                }
            }
            catch (Exception ex) { Failed(name,ex); }
        }
        Console.Error.WriteLine($"{databases} databases, {textures.Count} material references");
        var colors = reader.GetResources().Where(p => p.Value.FirstVariant.GetResourceType() == RimeLib.Content.Frostbite.ResourceType.DxTexture)
            .Select(p => p.Key.ToLowerInvariant()).Where(s => s.EndsWith("_d") || s.EndsWith("_c") || s.EndsWith("_diffuse"))
            .GroupBy(s => s[..s.LastIndexOf('_')].Replace("/textures/", "/"))
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var lines = new List<string>();
        var meshes = new Dictionary<GUID,string>();
        var props = new List<(string name, GUID mesh)>();
        foreach (var (name,partition) in reader.GetPartitions())
        {
            bool mesh = reader.TryGetResource(name,out var res) && res.FirstVariant.GetResourceType()==RimeLib.Content.Frostbite.ResourceType.MeshSet;
            if (!mesh && !reader.TryGetResource(name+"_mesh",out _)) continue;
            try
            {
                var db = converter.FromPartitionObject(name,partition.FirstVariant);
                if (db.PrimaryInstance is fb.MeshAsset asset)
                {
                    meshes[db.PartitionGuid] = name;
                    int index = 0;
                    foreach (var material in asset.Materials)
                    {
                        var key = (db.PartitionGuid,material.InstanceId);
                        textures.TryGetValue(key,out var binding);
                        string color = binding.variation == 0 ? binding.texture : null;
                        string source = "color";
                        var slot = db.Instances.OfType<fb.MeshMaterial>().FirstOrDefault(m => m.InstanceId == material.InstanceId);
                        if (slot != null)
                        {
                            foreach (var param in slot.Shader.VectorParameters)
                            {
                                var value = param.Value.x;
                                if (!float.IsFinite(value) || value < 0) continue;
                                string parameter = param.ParameterName.ToLowerInvariant();
                                if (parameter is "colortint" or "maincolor" or "basecolor" or "detaildiffusetint" && param.Value.y >= 0 && param.Value.z >= 0 &&
                                    value <= 1 && param.Value.y <= 1 && param.Value.z <= 1)
                                    lines.Add(FormattableString.Invariant($"tint\t{name}\t{index}\t{value}\t{param.Value.y}\t{param.Value.z}"));
                                if (parameter == "tilevalue" && value > 0 && value <= 128)
                                    lines.Add(FormattableString.Invariant($"tiling\t{name}\t{index}\t{value}"));
                                var roughness = parameter switch
                                {
                                    "smoothnessscale" => 1f - 0.255f * value,
                                    "smoothness" => 1f - value,
                                    "roughness" => value,
                                    _ => float.NaN
                                };
                                if (float.IsFinite(roughness))
                                    lines.Add(FormattableString.Invariant($"roughness\t{name}\t{index}\t{Math.Clamp(roughness,0.08f,1f)}"));
                            }
                        }
                        if (overrides.TryGetValue(key,out var tints))
                            foreach (var (hash,rgb) in tints)
                                lines.Add($"tint\t{name}\t{index}\t{rgb}\t{hash}");
                        if (normals.TryGetValue(key,out var maps))
                            foreach (var (hash,normal) in maps)
                                lines.Add($"normal\t{name}\t{index}\t{normal}\t{hash}");
                        if (color == null)
                        {
                            if (slot != null)
                            {
                                source = "shader";
                                foreach (var param in slot.Shader.TextureParameters.OrderBy(p => Rank(p.ParameterName)))
                                {
                                    if (Rank(param.ParameterName) == 100 || param.Value.IsNull()) continue;
                                    if (!reader.TryGetPartitionByGuid(param.Value.PartitionGuid,out var texture,out _)) continue;
                                    color = texture.ToLowerInvariant();
                                    break;
                                }
                                if (color == null && reader.TryGetPartitionByGuid(slot.Shader.Shader.PartitionGuid, out var shader, out _))
                                    color = ShaderColor(shader, shaders);
                            }
                            if (color == null)
                            {
                                source = "fallback";
                                if (name.EndsWith("_mesh") && asset.Materials.Count() == 1)
                                    colors.TryGetValue(name[..^5],out color);
                                color ??= binding.texture;
                            }
                        }
                        if (color != null) lines.Add($"{source}\t{name}\t{index}\t{color}");
                        if (variants.TryGetValue(key,out var options))
                            foreach (var (hash, option) in options)
                                if (option.texture != color)
                                    lines.Add($"variant\t{name}\t{index}\t{option.texture}\t{hash}");
                        index++;
                    }
                }
                else if (db.PrimaryInstance is fb.ObjectBlueprint blueprint &&
                    db.Instances.FirstOrDefault(i=>i.InstanceId==blueprint.Object.InstanceId) is fb.StaticModelEntityData obj)
                    props.Add((name,obj.Mesh.PartitionGuid));
            }
            catch (Exception ex) { Failed(name,ex); }
        }
        foreach (var (name,mesh) in props)
            if (meshes.TryGetValue(mesh,out var model)) lines.Add($"prop\t{name}\t{model}");
        foreach (var (name,resource) in reader.GetResources().Where(r => r.Key.EndsWith(".water.mesh")))
        {
            var bundle = resource.FirstVariant.GetContainedSuperbundle().Split('/');
            if (bundle.Length >= 3 && bundle[1].Equals("levels",StringComparison.OrdinalIgnoreCase))
                lines.Add($"water\t{bundle[2].ToLowerInvariant()}\t{name}");
        }
        // A road ribbon carries its original shader partition. Bind the same shader
        // on every map, including roads which reference another level's textures.
        var roadShaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name,part) in reader.GetPartitions().Where(p => p.Key.StartsWith("levels/") &&
                     p.Key.Split('/').Last().Contains("road")))
        {
            try
            {
                var db = new PartitionConverter().FromPartitionObject(name,part.FirstVariant);
                foreach (var road in db.Instances.OfType<fb.RoadData>())
                    if (reader.TryGetPartitionByGuid(road.Shader2d.PartitionGuid,out var shader,out _))
                        roadShaders.Add(shader);
            }
            catch (Exception) { errors++; }
        }
        foreach (string shader in roadShaders)
        {
            if (!shaders.TryGetValue(shader,out var candidates)) continue;
            var color = candidates.Where(path => path.EndsWith("_d") || path.EndsWith("_c"))
                .OrderBy(path => path,StringComparer.Ordinal).FirstOrDefault();
            if (color != null) lines.Add($"road\t{shader}\t{color}");
        }
        TerrainBindings(reader,lines,shaders);
        Blueprints.Append(reader,lines,meshes);
        lines.Sort(StringComparer.Ordinal);
        Console.Error.WriteLine($"{lines.Count} bindings, {props.Count} static blueprints, {errors} errors");
        return lines;
    }
}
