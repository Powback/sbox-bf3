using RimeLib.Content.Frostbite;
using RimeLib.Content.Mounting;
using RimeLib.Shader.Frostbite2_0;

static class ShaderIndex
{
    public static Dictionary<string, HashSet<string>> Read(IEngineMounter reader)
    {
        var result = new Dictionary<string,HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        int count = 0, failed = 0;
        var databases = reader.GetResources().Where(p => p.Value.FirstVariant.GetResourceType() is ResourceType.DxShaderDatabase or ResourceType.IShaderDatabase).OrderByDescending(p=>p.Value.FirstVariant.GetSize()).ToArray();
        Console.Error.WriteLine($"Reading {databases.Length} shader databases");
        foreach (var (name, res) in databases)
        {
            try
            {
                var resolver = new ShaderResolver();
                resolver.Initialize(res.FirstVariant, reader);
                foreach (var (key,values) in resolver.GetTexturesByShader())
                {
                    if (!result.TryGetValue(key,out var set)) result[key] = set = new(StringComparer.OrdinalIgnoreCase);
                    foreach (var value in values)
                        if (!string.IsNullOrEmpty(value) && reader.TryGetResource(value,out var tex) && tex.FirstVariant.GetResourceType() == ResourceType.DxTexture)
                            set.Add(value.ToLowerInvariant());
                }
            }
            catch (Exception e) { if (++failed <= 3) Console.Error.WriteLine($"{name}: {e.Message}"); }
            if (++count % 100 == 0) Console.Error.WriteLine($"{count} databases, {result.Count} shaders");
        }
        Console.Error.WriteLine($"{result.Count} shaders, {failed} failed databases");
        return result;
    }
}
