using Microsoft.Xna.Framework;

namespace Raccoon.Rendering;

/// <summary>One flat-shaded triangle. Vertices are wound clockwise when seen from outside (MonoGame's front face).</summary>
public readonly struct Tri
{
    public readonly Vector3 A, B, C;
    public readonly Color Color;

    public Tri(Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        A = a; B = b; C = c; Color = color;
    }
}

/// <summary>A bag of low-poly triangles. Each triangle is lit on its own, which gives the faceted look.</summary>
public sealed class Mesh
{
    public readonly List<Tri> Tris = new();

    /// <summary>Adds a triangle and fixes its winding so it faces <paramref name="outward"/>.</summary>
    public void AddTri(Vector3 a, Vector3 b, Vector3 c, Color color, Vector3 outward)
    {
        // Clockwise seen from outside means the right-handed cross product points inward.
        var cross = Vector3.Cross(b - a, c - a);
        if (Vector3.Dot(cross, outward) > 0f)
            (b, c) = (c, b);
        Tris.Add(new Tri(a, b, c, color));
    }

    /// <summary>Adds a triangle facing away from the origin (fine for convex shapes built around the origin).</summary>
    public void AddTri(Vector3 a, Vector3 b, Vector3 c, Color color) =>
        AddTri(a, b, c, color, (a + b + c) / 3f);

    /// <summary>Adds a quad given as four corners in loop order.</summary>
    public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Vector3 outward)
    {
        AddTri(a, b, c, color, outward);
        AddTri(a, c, d, color, outward);
    }

    public static Vector3 Normal(in Vector3 a, in Vector3 b, in Vector3 c)
    {
        var n = Vector3.Cross(c - a, b - a);
        float len = n.Length();
        return len > 1e-8f ? n / len : Vector3.Up;
    }
}
