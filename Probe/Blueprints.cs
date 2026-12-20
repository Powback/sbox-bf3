using System.Numerics;
using RimeLib.Content.Mounting;
using RimeLib.Frostbite.Core;
using RimeLib.Serialization;
using RimeLib.Serialization.Frostbite2_0;
using RimeLib.Serialization.Frostbite2_0.Ebx;

// Keep only geometry links. EBX objects, emitters and gameplay logic never run in Sandbox.
static class Blueprints
{
    record Link(GUID Target, Matrix4x4 Frame);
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
        var spawns = new Dictionary<string, List<Matrix4x4>>();
        int errors = 0;
        foreach (var (name, part) in reader.GetPartitions())
        {
            if (reader.TryGetResource(name, out _) || name.Contains("meshvariationdb")) continue;
            try
            {
                var type = EbxReader.ReadPrimaryTypeName(part.FirstVariant);
                bool indoor = name.StartsWith("levels/xp2_");
                bool outdoor = name.StartsWith("levels/mp_007/");
                bool spawn = (indoor && name.EndsWith("_spawners")) || (outdoor && name.EndsWith("_cq_l_logic"));
                if (!spawn && !((indoor || outdoor) && type is "LevelData" or "WorldPartData") &&
                    type is not ("ObjectBlueprint" or "VehicleBlueprint" or "SpatialPrefabBlueprint" or "PrefabBlueprint"
                        or "CustomizeSoldierData" or "SoldierBlueprint" or "CharacterBlueprint" or "EffectBlueprint"
                        or "EmitterTemplateData" or "SoldierSpawnTemplateData") &&
                    !(type == "UnlockAsset" && name.Contains("/visual/"))) continue;
                var db = converter.FromPartitionObject(name, part.FirstVariant);
                if (spawn)
                {
                    spawns[name.Split('/')[1]] = db.Instances.OfType<fb.AlternateSpawnEntityData>()
                        .Select(x => Frame(x.Transform)).ToList();
                    continue;
                }
                var links = new List<Link>();
                var local = db.Instances.ToDictionary(x => x.InstanceId);
                var identity = Matrix4x4.Identity;
                void Add(CtrRefBase target, Matrix4x4 frame)
                {
                    if (!target.IsNull()) links.Add(new(target.PartitionGuid, frame));
                }
                void Visit(DataContainerBase obj, Matrix4x4 parent)
                {
                    var frame = obj is fb.SpatialEntityData spatial ? Frame(spatial.Transform) * parent : parent;
                    switch (obj)
                    {
                        case fb.ReferenceObjectData x when !x.Excluded: Add(x.Blueprint, Frame(x.BlueprintTransform) * parent); break;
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
                                    if (local.GetValueOrDefault(member.MeshEntityType.InstanceId) is fb.RigidMeshEntityData rigid)
                                        Add(rigid.Mesh, placement);
                                    else if (local.GetValueOrDefault(member.MeshEntityType.InstanceId) is fb.CompositeMeshEntityData composite)
                                        Add(composite.Mesh, placement);
                                    else Add(member.MemberType, placement);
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
                if (links.Count > 0) nodes[db.PartitionGuid] = new(kind, name, links);
            }
            catch (Exception ex) { if (++errors <= 4) Console.Error.WriteLine($"Blueprint {name}: {ex.Message}"); }
        }
        var existing = lines.Where(s => s.StartsWith("prop\t")).Select(s => s.Split('\t')[1]).ToHashSet();
        foreach (var (id, node) in nodes)
        {
            if (existing.Contains(node.Name) || node.Kind is "UnlockAsset" or "WorldPartData" or "EmitterTemplateData") continue;
            var map = node.Kind == "LevelData";
            var parts = new List<string>();
            var active = new HashSet<GUID>();
            int budget = map ? 50000 : 2048;
            void Expand(GUID guid, Matrix4x4 parent)
            {
                if (--budget < 0 || active.Count >= 24) return;
                if (meshes.TryGetValue(guid, out var mesh))
                {
                    if (Math.Abs(parent.GetDeterminant()) > 0.00001f) parts.Add(mesh + "\t" + Encode(parent));
                    return;
                }
                if (!nodes.TryGetValue(guid, out var n) || (map && n.Kind == "EffectBlueprint") || !active.Add(guid)) return;
                foreach (var link in n.Links) Expand(link.Target, link.Frame * parent);
                active.Remove(guid);
            }
            Expand(id, Matrix4x4.Identity);
            if (parts.Count == 0 || budget < 0) continue;
            if (map)
            {
                var key = node.Name.Split('/')[1];
                Console.Error.WriteLine($"{key} {parts.Count} placements, {spawns.GetValueOrDefault(key)?.Count} spawns");
                if (!spawns.TryGetValue(key, out var starts) || starts.Count == 0) continue;
                foreach (var start in starts) lines.Add($"spawn\t{key}\t{Encode(start)}");
                foreach (var part in parts) lines.Add($"scene\t{key}\t{part}");
            }
            else foreach (var part in parts) lines.Add($"part\t{node.Name}\t{part}\t{node.Kind}");
        }
        Console.Error.WriteLine($"{nodes.Count} linked blueprints, {errors} errors");
    }
}
