using Sandbox;
using Sandbox.Mounting;

namespace Bf3;

sealed class PropPrefab(string id, string title) : ResourceLoader<Bf3Mount>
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
            obj.Components.Create<ModelRenderer>().Model = model;
            var box = obj.Components.Create<BoxCollider>();
            box.Center = model.Bounds.Center;
            box.Scale = model.Bounds.Size;
        }
        return prefab = builder.Create();
    }

    protected override void Shutdown()
    {
        if (prefab != null) PrefabBuilder.Destroy(prefab);
        prefab = null;
    }
}
