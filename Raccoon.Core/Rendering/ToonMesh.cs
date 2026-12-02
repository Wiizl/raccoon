using Microsoft.Xna.Framework;

namespace Raccoon.Rendering;

/// <summary>
/// A smooth mesh: a triangle list with a normal per vertex, so toon shading blends across faces
/// instead of showing facets. Built from a few primitives (ellipsoids, tapered cylinders) that fit
/// in the unit cube, so a part's scale is simply its radii.
/// Triangles wind clockwise seen from outside, which is MonoGame's front face.
/// </summary>
public sealed class ToonMesh
{
    public readonly List<Vector3> Positions = new();
    public readonly List<Vector3> Normals = new();
    public int TriangleCount => Positions.Count / 3;

    public void AddTri(Vector3 a, Vector3 na, Vector3 b, Vector3 nb, Vector3 c, Vector3 nc)
    {
        // Clockwise from outside means the right-handed cross product points inward.
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), na + nb + nc) > 0f)
        {
            (b, c) = (c, b);
            (nb, nc) = (nc, nb);
        }
        Positions.Add(a); Normals.Add(na);
        Positions.Add(b); Normals.Add(nb);
        Positions.Add(c); Normals.Add(nc);
    }

    /// <summary>Unit sphere (radius 1) with smooth normals.</summary>
    public static ToonMesh Sphere(int slices = 16, int stacks = 12)
    {
        var m = new ToonMesh();
        static Vector3 P(float phi, float theta) =>
            new(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));

        for (int i = 0; i < stacks; i++)
        {
            float phi0 = MathF.PI * i / stacks, phi1 = MathF.PI * (i + 1) / stacks;
            for (int j = 0; j < slices; j++)
            {
                float th0 = MathHelper.TwoPi * j / slices, th1 = MathHelper.TwoPi * (j + 1) / slices;
                Vector3 v00 = P(phi0, th0), v01 = P(phi0, th1), v10 = P(phi1, th0), v11 = P(phi1, th1);
                if (i != 0) m.AddTri(v00, v00, v01, v01, v11, v11);
                if (i != stacks - 1) m.AddTri(v00, v00, v11, v11, v10, v10);
            }
        }
        return m;
    }

    /// <summary>Round-sided tube along Y from -1 to 1, radius <paramref name="bottom"/> at -1 and <paramref name="top"/> at 1, capped.</summary>
    public static ToonMesh Tube(int sides, float bottom, float top)
    {
        var m = new ToonMesh();
        float slope = (bottom - top) / 2f;
        for (int j = 0; j < sides; j++)
        {
            float a0 = MathHelper.TwoPi * j / sides, a1 = MathHelper.TwoPi * (j + 1) / sides;
            Vector3 d0 = new(MathF.Cos(a0), 0, MathF.Sin(a0)), d1 = new(MathF.Cos(a1), 0, MathF.Sin(a1));
            var n0 = Vector3.Normalize(d0 + Vector3.Up * slope);
            var n1 = Vector3.Normalize(d1 + Vector3.Up * slope);
            Vector3 b0 = d0 * bottom - Vector3.UnitY, b1 = d1 * bottom - Vector3.UnitY;
            Vector3 t0 = d0 * top + Vector3.UnitY, t1 = d1 * top + Vector3.UnitY;
            m.AddTri(b0, n0, b1, n1, t1, n1);
            m.AddTri(b0, n0, t1, n1, t0, n0);
            m.AddTri(Vector3.UnitY, Vector3.Up, t0, Vector3.Up, t1, Vector3.Up);
            m.AddTri(-Vector3.UnitY, Vector3.Down, b0, Vector3.Down, b1, Vector3.Down);
        }
        return m;
    }
}
