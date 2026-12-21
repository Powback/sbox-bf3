using System;
using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace Bf3;

sealed class WaterModel(Landscape ground) : ResourceLoader<Bf3Mount>
{
    protected override object Load()
    {
        _ = ground.Tiles.Value;
        if (ground.Water.Count == 0) return null;
        var builder = Model.Builder.WithName(Path);
        var material = Material.Load("materials/water/water_canal.vmat");
        BBox? bounds = null;
        foreach (var (data,indices) in ground.Water)
        {
            var points = new Vector3[data.Length/5];
            var vertices = new Vertex[points.Length];
            for (int i=0;i<points.Length;i++)
            {
                int j=i*5;
                points[i]=new Vector3(data[j],data[j+1],data[j+2])*39.37008f;
                vertices[i]=new Vertex(points[i],Vector3.Up,Vector3.Forward,
                    new Vector4(data[j+3],data[j+4],0,0)) { Color=Color.White };
            }
            var box = BBox.FromPoints(points,0);
            bounds = bounds?.AddBBox(box) ?? box;
            var mesh = new Mesh(material) { Bounds=box };
            mesh.CreateVertexBuffer<Vertex>(vertices.Length,vertices);
            mesh.CreateIndexBuffer(indices.Length,indices);
            mesh.SetVertexRange(0,vertices.Length);
            mesh.SetIndexRange(0,indices.Length);
            builder.AddMesh(mesh);
            builder.AddTraceMesh(points.AsSpan(),indices.AsSpan());
            // Keep underground spaces outside the water trigger. BF3 only stores the surface.
            var down = Vector3.Down * (3*39.37008f);
            for (int i=0;i<indices.Length;i+=3)
            {
                var a=points[indices[i]];
                var b=points[indices[i+1]];
                var c=points[indices[i+2]];
                builder.AddCollisionHull(new List<Vector3>{a,b,c,a+down,b+down,c+down});
            }
        }
        return builder.WithViewBounds(bounds.Value).WithHullBounds(bounds.Value).Create();
    }
}
