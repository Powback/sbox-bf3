using System;
using System.Globalization;
using Sandbox;

namespace Bf3;

public readonly record struct LevelLight(Transform Pose, Color Tint, float Radius, float Inner, float Outer,int Layer=0)
{
    public static bool TryRead(string pose, string settings, out LevelLight light)
    {
        light = default;
        var fields = settings.Split(',');
        if (fields.Length != 7 || !Placement.TryRead("",pose,out var placement)) return false;
        var v = new float[7];
        for(int i=0;i<v.Length;i++)
            if (!float.TryParse(fields[i],NumberStyles.Float,CultureInfo.InvariantCulture,out v[i])
                || !float.IsFinite(v[i]) || v[i]<0) return false;
        if (v[3]<=0 || v[4]<=0 || v[5]>v[6] || v[6]>=180) return false;
        // Approximate Frostbite intensity with a square-root HDR gain. The two renderers
        // have different attenuation curves and exposure.
        var gain = MathF.Sqrt(v[3]);
        light = new(placement.Pose,new Color(v[0]*gain,v[1]*gain,v[2]*gain),v[4]*39.37008f,v[5],v[6]);
        return true;
    }

    public void Create(GameObject parent=null)
    {
        var obj = new GameObject(false,Outer>0 ? "Spot light" : "Point light")
        {
            // Mounted meshes use their original UVs and cannot sample baked direct light.
            Parent=parent, IsStatic=false, WorldPosition=Pose.Position, WorldRotation=Pose.Rotation
        };
        Light source;
        if (Outer>0)
        {
            var spot = obj.Components.Create<SpotLight>();
            spot.Radius=Radius;
            spot.ConeInner=Inner;
            spot.ConeOuter=Outer;
            source=spot;
        }
        else
        {
            var point = obj.Components.Create<PointLight>();
            point.Radius=Radius;
            source=point;
        }
        source.LightColor=Tint;
        // Avoid allocating a realtime shadow map for every indoor fixture.
        source.Shadows=false;
        obj.Tags.Add("bf3_light");
        obj.Enabled=true;
    }
}
