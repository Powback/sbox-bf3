using System.Numerics;
using RimeLib.Content.Mounting;
using RimeLib.Serialization.Frostbite2_0;

namespace Bf3;

static class Roads
{
    // Road ribbons are vector shapes, not model placements. Sample the same
    // triangle split as the ground so the surface follows the collision mesh.
    public static void Build(IEngineMounter reader,string key,
        (float X,float Z,float Step,float[] Heights,byte[] Layers,byte[] Weights)[] tiles,
        Action<int,string,float[],int[]> emit)
    {
        var converter = new PartitionConverter();
        var layers = reader.GetPartitions().Where(p => p.Key.StartsWith($"levels/{key}/") &&
            p.Key.Split('/').Last().Contains("road")).ToArray();
        if (layers.Length == 0) return;
        var lookup = new Dictionary<(int,int),int>();
        for (int i=0; i<tiles.Length; i++)
        {
            var t = tiles[i];
            float size = (float)Math.Sqrt(t.Layers.Length)*t.Step;
            for (float x=t.X; x<t.X+size; x+=128)
            for (float z=t.Z; z<t.Z+size; z+=128)
                lookup[((int)MathF.Floor(x/128),(int)MathF.Floor(z/128))] = i;
        }
        (int Tile,float Height) Height(Vector2 point)
        {
            if (!lookup.TryGetValue(((int)MathF.Floor(point.X/128),(int)MathF.Floor(point.Y/128)),out var id))
                return (-1,0);
            var t = tiles[id];
            int n = (int)Math.Sqrt(t.Layers.Length);
            float u=(point.X-t.X)/t.Step, v=(point.Y-t.Z)/t.Step;
            if (u<0 || v<0 || u>=n || v>=n) return (-1,0);
            int a=(int)v*(n+1)+(int)u;
            u-=(int)u;
            v-=(int)v;
            var h=t.Heights;
            return (id,u+v<=1 ? h[a]*(1-u-v)+h[a+1]*u+h[a+n+1]*v :
                h[a+n+2]*(u+v-1)+h[a+1]*(1-v)+h[a+n+1]*(1-u));
        }

        int count=0;
        foreach (var (name,part) in layers)
        foreach (var road in converter.FromPartitionObject(name,part.FirstVariant).Instances.OfType<fb.RoadData>())
        {
            if (road.Points.Count<2 || road.RibbonPoints.Count==0 ||
                !reader.TryGetPartitionByGuid(road.Shader2d.PartitionGuid,out var shader,out _)) continue;
            bool stripe=shader.Contains("marking",StringComparison.OrdinalIgnoreCase);
            string path=stripe ? "marking" : shader.Contains("unpaved",StringComparison.OrdinalIgnoreCase) ? "dirt" : "asphalt";
            int length=road.Points.Count;
            Vector2 Point(int i)
            {
                var p=road.Points[road.IsClosed ? (i+length)%length : Math.Clamp(i,0,length-1)];
                return new Vector2(p.x,p.z);
            }
            float distance=0;
            bool drawn=false;
            for (int i=0;i<(road.IsClosed ? length : length-1);i++)
            {
                var a=Point(i);
                var b=Point(i+1);
                float span=Vector2.Distance(a,b);
                if (span<0.001f || span>8192) continue;
                int WidthIndex(int point) => (int)Math.Round(point*(road.RibbonPoints.Count-1.0)/(length-1));
                var start=road.RibbonPoints[WidthIndex(i)];
                var end=road.RibbonPoints[WidthIndex((i+1)%length)];
                float width=MathF.Max(MathF.Abs(start.Left-start.Right),MathF.Abs(end.Left-end.Right));
                if (!(width>0 && width<100)) continue;
                var ta=(b-Point(i-1))*road.Tension;
                var tb=(Point(i+2)-a)*road.Tension;
                int rows=(int)Math.Ceiling(span), columns=(int)Math.Ceiling(width/1.5f);
                var vertices=new List<float>();
                var indices=new List<int>();
                var previous=a;
                int tile=Height((a+b)*0.5f).Tile;
                if (tile<0) continue;
                bool valid=true;
                for (int row=0;row<=rows && valid;row++)
                {
                    float t=(float)row/rows;
                    var center=a+(b-a)*(t*t*(3-2*t))+ta*(t*(t-1)*(t-1))+tb*(t*t*(t-1));
                    var tangent=(6*t*t-6*t)*(a-b)+(3*t*t-4*t+1)*ta+(3*t*t-2*t)*tb;
                    if (tangent.LengthSquared()<1e-8f) tangent=b-a;
                    var normal=Vector2.Normalize(new Vector2(-tangent.Y,tangent.X));
                    distance+=Vector2.Distance(previous,center);
                    previous=center;
                    float left=start.Left+(end.Left-start.Left)*t;
                    float right=start.Right+(end.Right-start.Right)*t;
                    for (int col=0;col<=columns;col++)
                    {
                        float u=(float)col/columns;
                        var p=center+normal*(left+(right-left)*u);
                        var sample=Height(p);
                        if (sample.Tile<0) { valid=false; break; }
                        vertices.Add(p.Y);
                        vertices.Add(p.X);
                        float y = road.StickToTerrain ? sample.Height : road.Points[i].y*(1-t)+road.Points[(i+1)%length].y*t;
                        vertices.Add(y+(stripe ? 0.085f : 0.045f));
                        vertices.Add(u);
                        vertices.Add(distance*road.UvTileFactor/width);
                        if (row==0 || col==0) continue;
                        int k=row*(columns+1)+col;
                        indices.Add(k-columns-2); indices.Add(k-1); indices.Add(k);
                        indices.Add(k-columns-2); indices.Add(k); indices.Add(k-columns-1);
                    }
                }
                if (!valid || indices.Count==0) continue;
                emit(tile,"road/"+shader,vertices.ToArray(),indices.ToArray());
                drawn=true;
            }
            if (drawn) count++;
            else Console.Error.WriteLine($"BF3 skipped {path}: {length} points, {road.RibbonPoints.Count} widths, {Point(0)} to {Point(length-1)}");
        }
        Console.Error.WriteLine($"BF3 {key} {count} road ribbons");
    }
}
