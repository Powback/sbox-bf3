using Sandbox;
using System;
using System.Globalization;

namespace Bf3;

readonly record struct Placement(string ModelName, Transform Pose, int Layer = 0)
{
    public static bool TryRead(string model, string values, out Placement placement)
    {
        placement = default;
        var fields = values.Split(',');
        if (fields.Length != 12) return false;
        var v = new float[12];
        for (int i = 0; i < v.Length; i++)
            if (!float.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !float.IsFinite(v[i])) return false;
        var forward = new Vector3(v[0], v[1], v[2]);
        var left = new Vector3(v[3], v[4], v[5]);
        var up = new Vector3(v[6], v[7], v[8]);
        float handedness = Vector3.Dot(Vector3.Cross(forward, left), up);
        if (Math.Abs(handedness) < 0.00001f) return false;
        var scale = new Vector3(forward.Length, left.Length * Math.Sign(handedness), up.Length);
        var origin = new Vector3(v[9], v[10], v[11]) * 39.37008f;
        placement = new Placement(model, new Transform(origin, Rotation.LookAt(forward.Normal, up.Normal), scale));
        return true;
    }
}
