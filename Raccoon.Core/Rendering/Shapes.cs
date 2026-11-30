using Microsoft.Xna.Framework;

namespace Raccoon.Rendering;

/// <summary>
/// Builders for the few primitive shapes everything in the game is made of.
/// Unit shapes fit in the cube [-1, 1], so a part's scale is simply its radii.
/// </summary>
public static class Shapes
{
    public delegate Color FaceColor(Vector3 normal, Vector3 center);

    private static readonly FaceColor White = (_, _) => Color.White;

    /// <summary>Faceted UV sphere of radius 1.</summary>
    public static Mesh Sphere(int slices, int stacks, FaceColor? color = null)
    {
        color ??= White;
        var m = new Mesh();
        static Vector3 P(float phi, float theta) =>
            new(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));

        for (int i = 0; i < stacks; i++)
        {
            float phi0 = MathF.PI * i / stacks, phi1 = MathF.PI * (i + 1) / stacks;
            for (int j = 0; j < slices; j++)
            {
                float th0 = MathHelper.TwoPi * j / slices, th1 = MathHelper.TwoPi * (j + 1) / slices;
                Vector3 v00 = P(phi0, th0), v01 = P(phi0, th1), v10 = P(phi1, th0), v11 = P(phi1, th1);
                var center = (v00 + v01 + v10 + v11) / 4f;
                var c = color(Vector3.Normalize(center), center);
                if (i == 0) m.AddTri(v00, v11, v10, c);
                else if (i == stacks - 1) m.AddTri(v00, v01, v10, c);
                else m.AddQuad(v00, v01, v11, v10, c, center);
            }
        }
        return m;
    }

    /// <summary>Cylinder along Y from -1 to 1 with radius 1.</summary>
    public static Mesh Cylinder(int sides, FaceColor? color = null)
    {
        color ??= White;
        var m = new Mesh();
        for (int j = 0; j < sides; j++)
        {
            float a0 = MathHelper.TwoPi * j / sides, a1 = MathHelper.TwoPi * (j + 1) / sides;
            var b0 = new Vector3(MathF.Cos(a0), -1, MathF.Sin(a0));
            var b1 = new Vector3(MathF.Cos(a1), -1, MathF.Sin(a1));
            var t0 = b0 with { Y = 1 };
            var t1 = b1 with { Y = 1 };
            var mid = ((b0 + b1) / 2f) with { Y = 0 };
            m.AddQuad(b0, b1, t1, t0, color(Vector3.Normalize(mid), mid), mid);
            m.AddTri(Vector3.Up, t0, t1, color(Vector3.Up, Vector3.Up), Vector3.Up);
            m.AddTri(Vector3.Down, b0, b1, color(Vector3.Down, Vector3.Down), Vector3.Down);
        }
        return m;
    }

    /// <summary>Cone with its base at y = -1 (radius 1) and its tip at y = 1.</summary>
    public static Mesh Cone(int sides, FaceColor? color = null)
    {
        color ??= White;
        var m = new Mesh();
        for (int j = 0; j < sides; j++)
        {
            float a0 = MathHelper.TwoPi * j / sides, a1 = MathHelper.TwoPi * (j + 1) / sides;
            var b0 = new Vector3(MathF.Cos(a0), -1, MathF.Sin(a0));
            var b1 = new Vector3(MathF.Cos(a1), -1, MathF.Sin(a1));
            var mid = ((b0 + b1) / 2f) with { Y = 0 };
            m.AddTri(b0, b1, Vector3.Up, color(Vector3.Normalize(mid), mid), mid);
            m.AddTri(Vector3.Down, b0, b1, color(Vector3.Down, Vector3.Down), Vector3.Down);
        }
        return m;
    }

    /// <summary>Unit cube from -1 to 1.</summary>
    public static Mesh Cube(FaceColor? color = null)
    {
        var m = new Mesh();
        AddBox(m, -Vector3.One, Vector3.One, color ?? White);
        return m;
    }

    /// <summary>
    /// Adds an axis-aligned box. With <paramref name="cell"/> &gt; 0 each face is split into roughly
    /// cell-sized tiles, so per-tile color jitter gives big surfaces a hand-made low-poly feel.
    /// </summary>
    public static void AddBox(Mesh m, Vector3 min, Vector3 max, FaceColor color, float cell = 0f)
    {
        for (int axis = 0; axis < 3; axis++)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                var n = Vector3.Zero;
                Set(ref n, axis, s);
                int ua = (axis + 1) % 3, va = (axis + 2) % 3;
                float w = Get(s < 0 ? min : max, axis);
                float u0 = Get(min, ua), u1 = Get(max, ua), v0 = Get(min, va), v1 = Get(max, va);
                int nu = cell > 0 ? Math.Max(1, (int)MathF.Round((u1 - u0) / cell)) : 1;
                int nv = cell > 0 ? Math.Max(1, (int)MathF.Round((v1 - v0) / cell)) : 1;
                for (int i = 0; i < nu; i++)
                {
                    for (int j = 0; j < nv; j++)
                    {
                        float ua0 = MathHelper.Lerp(u0, u1, (float)i / nu), ua1 = MathHelper.Lerp(u0, u1, (float)(i + 1) / nu);
                        float va0 = MathHelper.Lerp(v0, v1, (float)j / nv), va1 = MathHelper.Lerp(v0, v1, (float)(j + 1) / nv);
                        var p00 = Make(axis, w, ua, ua0, va, va0);
                        var p10 = Make(axis, w, ua, ua1, va, va0);
                        var p11 = Make(axis, w, ua, ua1, va, va1);
                        var p01 = Make(axis, w, ua, ua0, va, va1);
                        var center = (p00 + p11) / 2f;
                        m.AddQuad(p00, p10, p11, p01, color(n, center), n);
                    }
                }
            }
        }
    }

    private static Vector3 Make(int axis, float w, int ua, float u, int va, float v)
    {
        var p = Vector3.Zero;
        Set(ref p, axis, w);
        Set(ref p, ua, u);
        Set(ref p, va, v);
        return p;
    }

    private static float Get(Vector3 v, int axis) => axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    private static void Set(ref Vector3 v, int axis, float value)
    {
        if (axis == 0) v.X = value;
        else if (axis == 1) v.Y = value;
        else v.Z = value;
    }

    /// <summary>Appends <paramref name="src"/> transformed by <paramref name="world"/> and tinted.</summary>
    public static void Append(Mesh dst, Mesh src, Matrix world, Color tint)
    {
        var t = tint.ToVector3();
        foreach (var tri in src.Tris)
        {
            var c = new Color(tri.Color.ToVector3() * t);
            dst.Tris.Add(new Tri(Vector3.Transform(tri.A, world), Vector3.Transform(tri.B, world), Vector3.Transform(tri.C, world), c));
        }
    }
}
