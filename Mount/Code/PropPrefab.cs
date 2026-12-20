using Sandbox;
using System.Collections.Generic;
using Sandbox.Mounting;

namespace Bf3;

sealed class PropPrefab(string id, string title, List<Placement> parts = null) : ResourceLoader<Bf3Mount>
{
    PrefabFile prefab;
    protected override object Load()
    {
        var preview = $"mount://bf3/models/{id}.vmdl";
        var model = Model.Load(preview);
        if (model == null || model.IsError) throw new System.InvalidOperationException($"Missing model {id}");
        var builder = new PrefabBuilder().WithName(Path).WithMetadata("Title", title)
            .WithMetadata("PreviewModel", preview);
        using (builder.Scope())
        {
            var obj = new GameObject(true, title);
            if (parts == null) AddModel(obj, model);
            else foreach (var part in parts)
            {
                var childModel = Model.Load($"mount://bf3/models/{part.ModelName}.vmdl");
                if (childModel == null || childModel.IsError) continue;
                var child = new GameObject(false, part.ModelName) { Parent = obj, LocalTransform = part.Pose };
                AddModel(child, childModel);
                child.Enabled = true;
            }
        }
        return prefab = builder.Create();
    }

    static void AddModel(GameObject obj, Model model)
    {
        obj.Components.Create<ModelRenderer>().Model = model;
        var box = obj.Components.Create<BoxCollider>();
        box.Center = model.Bounds.Center;
        box.Scale = model.Bounds.Size;
    }

    protected override void Shutdown()
    {
        if (prefab != null) PrefabBuilder.Destroy(prefab);
        prefab = null;
    }
}
