using System.Numerics;
using RimeLib.Content.Mounting;
using RimeLib.Frostbite.Core;
using RimeLib.Serialization;
using RimeLib.Serialization.Frostbite2_0;
using RimeLib.Serialization.Frostbite2_0.Ebx;

// Export authored data, without executing Frostbite scripts.
static class Blueprints
{
    record Link(GUID Target, Matrix4x4 Frame, uint Variation = 0);
    record Bundle(string Path, Matrix4x4 Frame, string[] Modes, bool Streamed, bool AutoLoad);

    static int EventId(string name)
    {
        int hash=5381;
        foreach (char ch in name) hash=unchecked(hash*33 ^ ch);
        return hash;
    }
    static readonly int StreamIn = EventId("StreamIn"), StreamOut = EventId("StreamOut");
    record Node(string Kind, string Name, List<Link> Links);
    static Matrix4x4 Frame(fb.LinearTransform t) => new(
        t.right.x, t.right.y, t.right.z, 0, t.up.x, t.up.y, t.up.z, 0,
        t.forward.x, t.forward.y, t.forward.z, 0, t.trans.x, t.trans.y, t.trans.z, 1);

    static string Encode(Matrix4x4 m) => FormattableString.Invariant(
        $"{m.M33},{m.M31},{m.M32},{m.M13},{m.M11},{m.M12},{m.M23},{m.M21},{m.M22},{m.M43},{m.M41},{m.M42}");

    public static void Append(IEngineMounter reader, List<string> lines, Dictionary<GUID, string> meshes)
    {
        var converter = new PartitionConverter();
        var nodes = new Dictionary<GUID, Node>();
        var worlds = new Dictionary<string, GUID>(StringComparer.OrdinalIgnoreCase);
        var bundles = new Dictionary<GUID, List<Bundle>>();
        var cameras = new Dictionary<GUID,Matrix4x4[]>();
        var spawns = new Dictionary<GUID,(Matrix4x4 Pose,int Team)[]>();
        var lights = new Dictionary<GUID,List<(Matrix4x4 Pose,string Settings)>>();
        var objectives = new Dictionary<GUID,Matrix4x4[]>();
        var titles = new Dictionary<GUID, string>();
        var labels = new Dictionary<uint,string>();
        var terrain = reader.GetResources().Where(p => p.Key.EndsWith(".streamingtree"))
            .Select(p => p.Value.FirstVariant.GetContainedSuperbundle()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ground = new HashSet<GUID>();
        var hashes = new Dictionary<GUID,uint>();
        uint Variation(CtrRefBase reference)
        {
            if (reference.IsNull()) return 0;
            var id = reference.PartitionGuid;
            if (hashes.TryGetValue(id, out var hash)) return hash;
            if (reader.TryGetPartitionByGuid(id, out var path, out _) && reader.TryGetPartition(path, out var partition)
                && converter.FromPartitionObject(path, partition.FirstVariant).PrimaryInstance is fb.ObjectVariation variation)
                hash = variation.NameHash;
            return hashes[id] = hash;
        }
        int errors = 0;
        foreach (var (name, part) in reader.GetPartitions())
        {
            if (reader.TryGetResource(name, out _) || name.Contains("meshvariationdb")) continue;
            try
            {
                var type = EbxReader.ReadPrimaryTypeName(part.FirstVariant);
                if (type == "UITextDatabase")
                {
                    var text = (fb.UITextDatabase)converter.FromPartitionObject(name, part.FirstVariant).PrimaryInstance;
                    if (text.Language == fb.LanguageFormat.LanguageFormat_English &&
                        reader.TryGetChunk(text.BinaryChunk, out var chunk))
                    {
                        using var input = chunk.FirstVariant.GetReader();
                        ReadLabels(input.ReadBytes(checked((int)chunk.FirstVariant.GetSize())), labels);
                    }
                    continue;
                }
                bool world = name.StartsWith("levels/") && name.Count(c => c == '/') >= 2 &&
                    type is "LevelData" or "WorldPartData" or "SubWorldData";
                if (!world &&
                    type is not ("ObjectBlueprint" or "VehicleBlueprint" or "SpatialPrefabBlueprint" or "PrefabBlueprint"
                        or "CustomizeSoldierData" or "SoldierBlueprint" or "CharacterBlueprint" or "EffectBlueprint"
                        or "EmitterTemplateData" or "SoldierSpawnTemplateData") &&
                    !(type == "UnlockAsset" && name.Contains("/visual/"))) continue;
                var db = converter.FromPartitionObject(name, part.FirstVariant);
                if (db.PrimaryInstance is fb.LevelData level)
                {
                    if (level.LevelDescription.IsMenu) continue;
                    if (terrain.Contains(part.FirstVariant.GetContainedSuperbundle())) ground.Add(db.PartitionGuid);
                    titles[db.PartitionGuid] = level.LevelDescription.Name;
                }
                var flags = db.Instances.OfType<fb.CapturePointEntityData>()
                    .Where(c => c.TimeToGetControl > 0 && c.ShowOnMinimap)
                    .Select(c => Frame(c.Transform)).ToArray();
                if (flags.Length > 0) objectives[db.PartitionGuid]=flags;
                if (world)
                {
                    worlds[name] = db.PartitionGuid;
                    // Vehicle previews, cinematics and end-of-round cameras also use CameraEntityData.
                    var views = db.Instances.OfType<fb.CameraEntityData>()
                        .Where(c => c.Enabled && (c.NameId.Contains("spawn",StringComparison.OrdinalIgnoreCase)
                            || c.NameId.Contains("deploy",StringComparison.OrdinalIgnoreCase)))
                        .OrderByDescending(c => c.Priority).Select(c => Frame(c.Transform)).ToArray();
                    if (views.Length > 0) cameras[db.PartitionGuid] = views;
                    var points = db.Instances.OfType<fb.AlternateSpawnEntityData>().Where(x => x.Enabled).Select(x => (Frame(x.Transform),(int)x.Team)).ToArray();
                    if (points.Length != 0) spawns[db.PartitionGuid] = points;
                }
                var links = new List<Link>();
                var local = db.Instances.ToDictionary(x => x.InstanceId);
                var controlled = db.Instances.OfType<fb.EntityBusData>().SelectMany(bus=>bus.EventConnections)
                    .Where(e=>e.TargetEvent.Id==StreamIn || e.TargetEvent.Id==StreamOut)
                    .Select(e=>e.Target.InstanceId).ToHashSet();
                var identity = Matrix4x4.Identity;
                void Add(CtrRefBase target, Matrix4x4 frame, uint variation = 0)
                {
                    if (!target.IsNull()) links.Add(new(target.PartitionGuid, frame, variation));
                }
                void Visit(DataContainerBase obj, Matrix4x4 parent)
                {
                    var frame = obj is fb.SpatialEntityData spatial ? Frame(spatial.Transform) * parent : parent;
                    switch (obj)
                    {
                        case fb.LocalLightEntityData lamp when lamp.Visible && lamp.Radius>0 && lamp.Intensity>0:
                            if (!lights.TryGetValue(db.PartitionGuid,out var sources)) lights[db.PartitionGuid]=sources=new();
                            var c = lamp.Color;
                            var spot = lamp as fb.SpotLightEntityData;
                            sources.Add((frame,FormattableString.Invariant($"{c.x},{c.y},{c.z},{lamp.Intensity},{lamp.Radius},{spot?.ConeInnerAngle ?? 0},{spot?.ConeOuterAngle ?? 0}")));
                            break;
                        case fb.SubWorldReferenceObjectData x when world && !x.Excluded && !string.IsNullOrEmpty(x.BundleName):
                            // Streaming references frequently have a null Blueprint. Resolve by bundle after all partitions are indexed.
                            bool streamed = controlled.Contains(x.InstanceId);
                            if (!streamed && !x.AutoLoad && !x.InclusionSettings.IsNull()) break;
                            var options = new List<string>();
                            if (local.GetValueOrDefault(x.InclusionSettings.InstanceId) is fb.SubWorldInclusionSettings settings)
                                foreach (var setting in settings.Settings)
                                    if (local.GetValueOrDefault(setting.InstanceId) is fb.SubWorldInclusionSetting rule)
                                        options.AddRange(rule.EnabledOptions);
                            if (!bundles.TryGetValue(db.PartitionGuid, out var pending)) bundles[db.PartitionGuid] = pending = new();
                            pending.Add(new(x.BundleName, Frame(x.BlueprintTransform) * parent, options.ToArray(), streamed, x.AutoLoad));
                            break;
                        case fb.ReferenceObjectData x when !x.Excluded: Add(x.Blueprint, Frame(x.BlueprintTransform) * parent, Variation(x.ObjectVariation)); break;
                        case fb.BangerEntityData x: Add(x.Mesh, frame); break;
                        case fb.MeshProxyEntityData x: Add(x.Mesh, frame); break;
                        case fb.PickupEntityData x: Add(x.Mesh, frame); break;
                        case fb.VehicleEntityData x: Add(x.Mesh, frame); break;
                        case fb.VegetationBaseEntityData x: Add(x.Mesh, frame); break;
                        case fb.StaticModelEntityData x: Add(x.Mesh, frame); break;
                        case fb.DynamicModelEntityData x: Add(x.Mesh, frame); break;
                        case fb.BreakableModelEntityData x: Add(x.Mesh, frame); break;
                        case fb.RigidMeshEntityData x: Add(x.Mesh, frame); break;
                        case fb.CompositeMeshEntityData x: Add(x.Mesh, frame); break;
                        case fb.SoldierEntityData x:
                            foreach (var body in x.Meshes3p) Add(body.Mesh.IsNull() ? body.MeshBlueprint : body.Mesh, frame);
                            break;
                        case fb.StaticModelGroupEntityData group:
                            var physics = local.GetValueOrDefault(group.PhysicsData.InstanceId) as fb.PhysicsEntityData;
                            var poses = new List<Matrix4x4>();
                            if (physics != null && local.GetValueOrDefault(physics.Asset.InstanceId) is fb.HavokAsset asset &&
                                reader.TryGetResource(asset.Name, out var data))
                            {
                                var havok = new RimeLib.Havok.Frostbite2_0.Converters.HavokConverter();
                                foreach (var pose in havok.GetTransforms(data.FirstVariant, reader))
                                {
                                    var q = pose.Rotation;
                                    var transform = Matrix4x4.CreateFromQuaternion(new Quaternion(q.X, q.Y, q.Z, q.W));
                                    transform.Translation = pose.Position;
                                    poses.Add(transform);
                                }
                            }
                            int index = 0;
                            foreach (var member in group.MemberDatas)
                                for (int i = 0; i < member.InstanceCount; i++)
                                {
                                    Matrix4x4 placement;
                                    if (i < member.InstanceTransforms.Count) placement = Frame(member.InstanceTransforms[i]);
                                    else if (index < poses.Count)
                                    {
                                        placement = poses[index++];
                                        if (i < member.InstanceScale.Count && member.InstanceScale[i] > 0)
                                            placement = Matrix4x4.CreateScale(member.InstanceScale[i]) * placement;
                                    }
                                    else break;
                                    placement *= frame;
                                    uint hash = i < member.InstanceObjectVariation.Count ? member.InstanceObjectVariation[i] : 0;
                                    if (local.GetValueOrDefault(member.MeshEntityType.InstanceId) is fb.RigidMeshEntityData rigid)
                                        Add(rigid.Mesh, placement, hash);
                                    else if (local.GetValueOrDefault(member.MeshEntityType.InstanceId) is fb.CompositeMeshEntityData composite)
                                        Add(composite.Mesh, placement, hash);
                                    else Add(member.MemberType, placement, hash);
                                }
                            break;
                        case fb.EmitterEntityData x: Add(x.Emitter, frame); break;
                        case fb.EffectEntityData x:
                            foreach (var child in x.Components)
                                if (local.GetValueOrDefault(child.InstanceId) is fb.EmitterEntityData emitter)
                                    Add(emitter.Emitter, Frame(emitter.Transform) * frame);
                            break;
                    }
                }
                string kind = type;
                switch (db.PrimaryInstance)
                {
                    case fb.ObjectBlueprint bp:
                        Visit(local.GetValueOrDefault(bp.Object.InstanceId), identity);
                        break;
                    case fb.PrefabBlueprint bp:
                        foreach (var obj in bp.Objects) Visit(local.GetValueOrDefault(obj.InstanceId), identity);
                        break;
                    case fb.CustomizeCharacterData character:
                        foreach (var group in character.VisualGroups)
                            foreach (var visual in group.Visual.Take(1)) Add(visual, identity);
                        break;
                    case fb.SoldierSpawnTemplateData soldier: Add(soldier.CustomizeSoldierData, identity); break;
                    case fb.UnlockAsset unlock: foreach (var asset in unlock.LinkedTo) Add(asset, identity); break;
                    case fb.EmitterTemplateData emitter: Add(emitter.Mesh, identity); break;
                }
                if (world || lights.ContainsKey(db.PartitionGuid) || links.Count > 0 || flags.Length > 0) nodes[db.PartitionGuid] = new(kind, name, links);
            }
            catch (Exception ex) { if (++errors <= 4) Console.Error.WriteLine($"Blueprint {name}: {ex.Message}"); }
        }
        var existing = lines.Where(s => s.StartsWith("prop\t")).Select(s => s.Split('\t')[1]).ToHashSet();
        foreach (var (id, node) in nodes)
        {
            if (existing.Contains(node.Name) || node.Kind is "UnlockAsset" or "WorldPartData" or "SubWorldData" or "EmitterTemplateData") continue;
            var map = node.Kind == "LevelData";
            static bool IsTdm(string name) => name.StartsWith("TeamDeathMatch", StringComparison.OrdinalIgnoreCase);
            var modes = map && bundles.TryGetValue(id,out var layouts)
                ? layouts.SelectMany(x=>x.Modes).Distinct().OrderByDescending(x=>x.Contains("Large"))
                    .ThenBy(x=>x,StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();
            var primary = modes.FirstOrDefault();
            Emit(primary,false);
            var tdm = modes.FirstOrDefault(IsTdm);
            if (tdm != null && tdm != primary) Emit(tdm,true);

            void Emit(string mode,bool alternate)
            {
                var parts = new List<string>();
                var active = new HashSet<GUID>();
                int budget = map ? 500000 : 2048;
                var viewsForMap = new HashSet<Matrix4x4>();
                var layers = new List<(int Parent, string Path, bool AutoLoad)>();
                var starts = new HashSet<(Matrix4x4 Pose,int Team,int Layer)>();
                var illumination = new HashSet<string>();
                var goals = new HashSet<(Matrix4x4 Pose,int Layer)>();
                static string LayerSuffix(int layer) => layer==0 ? "" : $"\t@{layer}";
                void Expand(GUID guid, Matrix4x4 parent, uint variation = 0, int layer = 0)
                {
                    if (--budget < 0 || active.Count >= 24) return;
                    if (meshes.TryGetValue(guid, out var mesh))
                    {
                        if (Math.Abs(parent.GetDeterminant()) > 0.00001f) parts.Add(mesh + "\t" + Encode(parent) + (map && variation != 0 ? $"\t{variation}" : "") + LayerSuffix(layer));
                        return;
                    }
                    if (!nodes.TryGetValue(guid, out var n) || (map && n.Kind == "EffectBlueprint") || !active.Add(guid)) return;
                    if (map && lights.TryGetValue(guid,out var sources))
                        foreach (var source in sources)
                            illumination.Add(Encode(source.Pose * parent) + "\t" + source.Settings + LayerSuffix(layer));
                    if (map && cameras.TryGetValue(guid,out var views))
                        foreach (var view in views) viewsForMap.Add(view * parent);
                    if (map && spawns.TryGetValue(guid, out var points))
                        foreach (var point in points) starts.Add((point.Pose * parent,point.Team,layer));
                    if (map && objectives.TryGetValue(guid,out var targets))
                        foreach (var targetPose in targets) goals.Add((targetPose * parent,layer));
                    if (map && bundles.TryGetValue(guid, out var children))
                        foreach (var child in children)
                            if ((child.Modes.Length == 0 || child.Modes.Contains(mode)) && worlds.TryGetValue(child.Path, out var target))
                            {
                                int childLayer=layer;
                                if (child.Streamed)
                                {
                                    layers.Add((layer,child.Path,child.AutoLoad));
                                    childLayer=layers.Count;
                                }
                                Expand(target, child.Frame * parent, layer:childLayer);
                            }
                    foreach (var link in n.Links) Expand(link.Target, link.Frame * parent, link.Variation != 0 ? link.Variation : variation,layer);
                    active.Remove(guid);
                }
                Expand(id, Matrix4x4.Identity);
                if (parts.Count == 0 || budget < 0) return;
                if (map)
                {
                    var baseKey = node.Name.Split('/')[1];
                    var key = alternate ? baseKey + "_tdm" : baseKey;
                    Console.Error.WriteLine($"{key} {parts.Count} placements, {starts.Count} spawns, {mode}");
                    var label = titles[id] ?? "";
                    uint hash = uint.MaxValue;
                    foreach (char c in label) hash = unchecked(hash * 33 + c);
                    var title = labels.GetValueOrDefault(hash, label.StartsWith("ID_") || label.Length == 0 ? key : label);
                    if (title.Any(char.IsControl)) title = key;
                    if (mode != null && IsTdm(mode))
                    {
                        lines.Add($"layout\t{key}\t{baseKey}\ttdm");
                        title += " · Team Deathmatch";
                    }
                    lines.Add($"level\t{key}\t{title}\t{(ground.Contains(id) ? 1 : 0)}");
                    for (int i=0; i<layers.Count; i++)
                    {
                        var layer=layers[i];
                        lines.Add($"subworld\t{key}\t{i+1}\t{layer.Parent}\t{(layer.AutoLoad ? 1 : 0)}\t{layer.Path}");
                    }
                    foreach (var source in illumination) lines.Add($"light\t{key}\t{source}");
                    foreach (var view in viewsForMap) lines.Add($"camera\t{key}\t{Encode(view)}");
                    foreach (var start in starts) lines.Add($"spawn\t{key}\t{Encode(start.Pose)}\t{start.Team}{LayerSuffix(start.Layer)}");
                    if (mode?.Contains("Conquest",StringComparison.OrdinalIgnoreCase) == true)
                        foreach (var goal in goals) lines.Add($"objective\t{key}\t{Encode(goal.Pose)}{LayerSuffix(goal.Layer)}");
                    // Animated destruction can include both states at a single placement.
                    var animated = parts.Where(p => p.StartsWith("animations/")).Select(p => p.Split('\t')[1]).ToHashSet();
                    parts.RemoveAll(p => p.Contains("_animation_ruin_mesh\t") && animated.Contains(p.Split('\t')[1]));
                    // Some destructible buildings link the post-destruction shell at
                    // the same transform. Leave standalone ruins elsewhere intact.
                    static string PoseKey(string p) => string.Join("\t",p.Split('\t').Take(2));
                    var intact = parts.Select(PoseKey).ToHashSet(StringComparer.Ordinal);
                    parts.RemoveAll(p => p.Contains("_destruction_ruin_mesh\t") &&
                        intact.Contains(PoseKey(p).Replace("_destruction_ruin_mesh\t","_destruction_mesh\t")));
                    foreach (var part in parts.Distinct(StringComparer.Ordinal)) lines.Add($"scene\t{key}\t{part}");
                }
                else foreach (var part in parts) lines.Add($"part\t{node.Name}\t{part}\t{node.Kind}");
            }
        }
        Console.Error.WriteLine($"{nodes.Count} linked blueprints, {errors} errors");
    }

    // English UI labels use offsets relative to the string pool.
    static void ReadLabels(byte[] data, Dictionary<uint,string> labels)
    {
        if (data.Length < 20 || BitConverter.ToUInt32(data) != 0x39000) return;
        int count = BitConverter.ToInt32(data,8);
        int index = checked(8 + BitConverter.ToInt32(data,12));
        int pool = checked(8 + BitConverter.ToInt32(data,16));
        if (index < 20 || pool > data.Length || pool < index || count > (pool-index)/8) return;
        for (int i = 0; i < count; i++, index += 8)
        {
            uint offset = BitConverter.ToUInt32(data,index+4);
            if (offset >= data.Length-pool) continue;
            int start = pool+(int)offset;
            int end = Array.IndexOf(data,(byte)0,start,Math.Min(128,data.Length-start));
            if (end <= start) continue;
            var value = System.Text.Encoding.Latin1.GetString(data,start,end-start).Trim();
            if (value.Length > 0) labels[BitConverter.ToUInt32(data,index)] = value;
        }
    }
}
