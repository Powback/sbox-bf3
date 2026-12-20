using RimeLib.Content.Mounting;
using RimeLib.Serialization.Frostbite2_0;
using RimeLib.Frostbite.Core;

static class Bindings
{
    static int Rank(string name) => name.ToLowerInvariant() switch
    {
        "diffuse" => 0,
        "maindiffuse" or "maintexture" or "albedo" or "basecolor" => 1,
        "color" or "diffusetexture" or "diffuse1" => 2,
        "tilediffuse" or "texture" => 3,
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
        return primary.Length == 1 ? primary[0] : null;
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
                    foreach (var (parameter, texture) in mat.Textures)
                    {
                        int rank = Rank(parameter);
                        if (rank == 100 || texture.IsNull()) continue;
                        if (textures.TryGetValue(key, out var old) && (old.variation < variation ||
                            (old.variation == variation && old.rank <= rank))) continue;
                        if (reader.TryGetPartitionByGuid(texture.PartitionGuid, out var path, out _))
                            textures[key] = (variation,rank,path.ToLowerInvariant());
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
                        if (textures.TryGetValue((db.PartitionGuid,material.InstanceId),out var binding))
                            lines.Add($"color\t{name}\t{index}\t{binding.texture}");
                        else
                        {
                            var slot = db.Instances.OfType<fb.MeshMaterial>().FirstOrDefault(m => m.InstanceId == material.InstanceId);
                            string color = null;
                            if (slot != null && reader.TryGetPartitionByGuid(slot.Shader.Shader.PartitionGuid, out var shader, out _))
                                color = ShaderColor(shader, shaders);
                            if (color != null) lines.Add($"shader\t{name}\t{index}\t{color}");
                            else if (name.EndsWith("_mesh") && asset.Materials.Count() == 1)
                            {
                                colors.TryGetValue(name[..^5],out color);
                                if (color != null) lines.Add($"fallback\t{name}\t{index}\t{color}");
                            }
                        }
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
        Blueprints.Append(reader,lines,meshes);
        lines.Sort(StringComparer.Ordinal);
        Console.Error.WriteLine($"{lines.Count} bindings, {props.Count} static blueprints, {errors} errors");
        return lines;
    }
}
