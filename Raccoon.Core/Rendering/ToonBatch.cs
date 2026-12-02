using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.Rendering;

/// <summary>
/// Collects toon-shaded triangles on the CPU and draws them with MonoGame's BasicEffect (no custom shader to build).
/// Lighting is a soft two-band ramp under cool moonlight, plus a rim light that keeps characters readable at night.
/// Outlines use the "inverted hull" trick: a copy pushed out along the normals, drawn dark with its front faces culled.
/// </summary>
public sealed class ToonBatch
{
    /// <summary>Direction toward the moon.</summary>
    public static readonly Vector3 LightDir = Vector3.Normalize(new Vector3(-0.45f, 0.8f, 0.4f));
    private static readonly Vector3 ShadowTint = new(0.55f, 0.55f, 0.7f);
    private static readonly Vector3 RimColor = new(0.78f, 0.84f, 1.0f);

    private VertexPositionColor[] _vertices = new VertexPositionColor[3 * 4096];
    private int _count;

    public void Clear() => _count = 0;

    /// <summary>Transforms and shades a mesh. <paramref name="rim"/> is the strength of the edge light.</summary>
    public void AddLit(ToonMesh mesh, in Matrix world, Color color, Vector3 eye, float rim = 0.2f)
    {
        var normalMatrix = Matrix.Transpose(Matrix.Invert(world));
        var baseColor = color.ToVector3();
        Ensure(mesh.Positions.Count);
        for (int i = 0; i < mesh.Positions.Count; i++)
        {
            var p = Vector3.Transform(mesh.Positions[i], world);
            var n = Vector3.Normalize(Vector3.TransformNormal(mesh.Normals[i], normalMatrix));
            _vertices[_count++] = new VertexPositionColor(p, Shade(baseColor, n, Vector3.Normalize(eye - p), rim));
        }
    }

    /// <summary>Adds the mesh pushed out by <paramref name="width"/> along its normals, in one flat color.</summary>
    public void AddOutline(ToonMesh mesh, in Matrix world, float width, Color color)
    {
        var normalMatrix = Matrix.Transpose(Matrix.Invert(world));
        Ensure(mesh.Positions.Count);
        for (int i = 0; i < mesh.Positions.Count; i++)
        {
            var p = Vector3.Transform(mesh.Positions[i], world);
            var n = Vector3.Normalize(Vector3.TransformNormal(mesh.Normals[i], normalMatrix));
            _vertices[_count++] = new VertexPositionColor(p + n * width, color);
        }
    }

    public void Draw(GraphicsDevice device, Effect effect)
    {
        if (_count == 0) return;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleList, _vertices, 0, _count / 3);
        }
    }

    private void Ensure(int more)
    {
        if (_count + more > _vertices.Length)
            Array.Resize(ref _vertices, Math.Max(_vertices.Length * 2, _count + more));
    }

    /// <summary>The toon ramp for one surface point (also used to bake the static scenery, with no rim).</summary>
    public static Color Shade(Vector3 baseColor, Vector3 n, Vector3 toEye, float rim)
    {
        float ndl = Vector3.Dot(n, LightDir);
        float lit = SmoothStep(-0.15f, 0.25f, ndl);
        var c = Vector3.Lerp(baseColor * ShadowTint, baseColor, lit);
        c += baseColor * 0.08f * MathF.Max(n.Y, 0f);                 // sky bounce
        float edge = 1f - MathF.Abs(Vector3.Dot(n, toEye));
        c = Vector3.Lerp(c, RimColor, SmoothStep(0.55f, 0.92f, edge) * rim);
        return new Color(Vector3.Clamp(c, Vector3.Zero, Vector3.One));
    }

    private static float SmoothStep(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
