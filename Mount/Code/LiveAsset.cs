using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Bf3;

sealed class LiveAsset(Func<string,Stream> open, string[] row, bool model, long size, bool world = false, string variant = null) : ResourceLoader<Bf3Mount>
{
    public string Description => $"{row[0]}  {size} bytes  {row[2]}";

    public static bool Supports(string[] row, bool model)
    {
        var path = row[3];
        if (path.Split('/').Any(s => s is "" or "." or "..") || path.Contains('\\') || path.Contains(':') ||
            !(path.EndsWith(".cas") || path.EndsWith(".sb")) ||
            !long.TryParse(row[4], out var offset) || offset < 0 ||
            !int.TryParse(row[5], out var length) || length <= 0 || !bool.TryParse(row[6], out _)) return false;
        if (model) return row[7].Length > 0;
        var info = row[7].Split(',');
        return info.Length == 5 && info[3] is "DXT1" or "DXT3" or "DXT5" or "NormalDXT1" or "NormalDXT5RGA";
    }

    protected override object Load()
    {
        try
        {
            using var input = open(row[3]);
            var data = Chunk.Read(input, long.Parse(row[4]), int.Parse(row[5]), bool.Parse(row[6]));
            if (model) return BuildModel(data);
            var info = row[7].Split(',');
            if (data.Length != int.Parse(info[4])) throw new InvalidDataException("Mip size mismatch");
            var format = info[3] switch
            {
                "DXT1" or "NormalDXT1" => ImageFormat.DXT1,
                "DXT3" => ImageFormat.DXT3,
                _ => ImageFormat.DXT5
            };
            int width = int.Parse(info[0]), height = int.Parse(info[1]), levels = Math.Max(1,int.Parse(info[2]));
            var offsets = new int[levels+1];
            for (int level=0; level<levels; level++)
            {
                int x = (Math.Max(1,width >> level)+3)/4;
                int y = (Math.Max(1,height >> level)+3)/4;
                offsets[level+1] = offsets[level] + x*y*(format == ImageFormat.DXT1 ? 8 : 16);
            }
            if (offsets[levels] != data.Length) throw new InvalidDataException("Invalid block layout");
            return Texture.Create(width,height,format).WithStaticUsage().WithMipSource(levels, request =>
            {
                foreach (var mip in request)
                    data.AsSpan(offsets[mip.Level], offsets[mip.Level+1]-offsets[mip.Level]).CopyTo(mip.Data);
            }).Finish();
        }
        catch (Exception ex)
        {
            Host.Warn($"BF3 {Path}: {ex.Message}");
            return null;
        }
    }

    Model BuildModel(byte[] data)
    {
        var builder = Model.Builder.WithName(Path);
        var bounds = new BBox();
        bool firstPart = true;
        float Read(int index, int width) => width == 2
            ? (float)BitConverter.ToHalf(data,index) : BitConverter.ToSingle(data,index);
        foreach (var part in row[7].Split(';'))
        {
            var vertices = new List<Vertex>();
            var indices = new List<int>();
            var f = part.Split(',');
            int start = int.Parse(f[0]), stride = int.Parse(f[1]), count = int.Parse(f[2]);
            int pos = int.Parse(f[3]), width = f[4].StartsWith("Half") ? 2 : 4;
            int first = int.Parse(f[5]), triangles = int.Parse(f[6]), uv = int.Parse(f[7]);
            int tex = f[8].StartsWith("Half") ? 2 : f[8].StartsWith("Float") ? 4 : 0;
            if (count is <= 0 or > 65536 || start < 0 || stride <= 0 || start+(long)stride*count > data.Length ||
                first < 0 || triangles <= 0 || first+6L*triangles > data.Length)
                throw new InvalidDataException("Invalid mesh subset");
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var tangents = new Vector3[count];
            var bitangents = new Vector3[count];
            var uvs = new Vector4[count];
            for (int i=0; i<count; i++)
            {
                int t = start + stride*i + uv;
                if (tex != 0) uvs[i] = new Vector4(Read(t,tex), Read(t+tex,tex),0,0);
                int p = start + stride*i + pos;
                // Frostbite Y up, metres to Source Z up, inches.
                positions[i] = new Vector3(Read(p+2*width,width), Read(p,width), Read(p+width,width)) * 39.37008f;
            }
            for (int i=0; i<triangles; i++)
            {
                int p = first + 6*i;
                int a = BitConverter.ToUInt16(data,p), b = BitConverter.ToUInt16(data,p+2), c = BitConverter.ToUInt16(data,p+4);
                var n = Vector3.Cross(positions[b]-positions[a], positions[c]-positions[a]);
                var du = uvs[b] - uvs[a];
                var dv = uvs[c] - uvs[a];
                float det = du.x*dv.y - du.y*dv.x;
                if (Math.Abs(det) > 1e-9f)
                {
                    var e1 = positions[b]-positions[a];
                    var e2 = positions[c]-positions[a];
                    var tangent = (e1*dv.y - e2*du.y)/det;
                    var bitangent = (e2*du.x - e1*dv.x)/det;
                    tangents[a] += tangent; tangents[b] += tangent; tangents[c] += tangent;
                    bitangents[a] += bitangent; bitangents[b] += bitangent; bitangents[c] += bitangent;
                }
                normals[a] += n;
                normals[b] += n;
                normals[c] += n;
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
            for (int i=0; i<count; i++)
            {
                var n = normals[i].LengthSquared > 0 ? normals[i].Normal : Vector3.Up;
                var t = tangents[i] - n * Vector3.Dot(n,tangents[i]);
                var tangent = t.LengthSquared > 1e-10f ? t.Normal :
                    Vector3.Cross(Math.Abs(n.z) < 0.99f ? Vector3.Up : Vector3.Right,n).Normal;
                float sign = Vector3.Dot(Vector3.Cross(n,tangent),bitangents[i]) < 0 ? -1 : 1;
                vertices.Add(new Vertex(positions[i],n,tangent,uvs[i]) { Color = Color.White,
                    Tangent = new Vector4(tangent.x,tangent.y,tangent.z,sign) });
            }
            var section = BBox.FromPoints(positions, 0);
            if (firstPart) bounds = section;
            else bounds = bounds.AddBBox(section);
            firstPart = false;
            var mesh = new Mesh(Host.Surface(row[2], f.Length > 9 ? f[9] : "0", variant)) { Bounds = section };
            mesh.CreateVertexBuffer<Vertex>(vertices.Count,vertices);
            mesh.CreateIndexBuffer(indices.Count,indices);
            mesh.SetVertexRange(0,vertices.Count);
            mesh.SetIndexRange(0,indices.Count);
            builder.AddMesh(mesh);
            // Editor viewport picks use render traces, independently of physics.
            var faces = indices.ToArray();
            builder.AddTraceMesh(positions.AsSpan(), faces.AsSpan());
            if (world) builder.AddCollisionMesh(positions.AsSpan(), faces.AsSpan());
        }
        return builder.WithViewBounds(bounds).WithHullBounds(bounds).Create();
    }
}
