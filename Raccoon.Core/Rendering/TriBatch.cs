using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.Rendering;

/// <summary>Growable list of colored world-space triangles, ready to hand to the GPU.</summary>
public sealed class TriBatch
{
    public VertexPositionColor[] Vertices = new VertexPositionColor[3 * 1024];
    public int VertexCount;

    public int TriangleCount => VertexCount / 3;

    public void Clear() => VertexCount = 0;

    public void Add(in Vector3 a, in Vector3 b, in Vector3 c, Color color)
    {
        if (VertexCount + 3 > Vertices.Length)
            Array.Resize(ref Vertices, Vertices.Length * 2);
        Vertices[VertexCount++] = new VertexPositionColor(a, color);
        Vertices[VertexCount++] = new VertexPositionColor(b, color);
        Vertices[VertexCount++] = new VertexPositionColor(c, color);
    }

    /// <summary>Transforms, lights and adds a mesh.</summary>
    public void AddLit(Mesh mesh, in Matrix world, Color tint, Vector3 eye, float rim, bool fog)
    {
        var t = tint.ToVector3();
        foreach (var tri in mesh.Tris)
        {
            var a = Vector3.Transform(tri.A, world);
            var b = Vector3.Transform(tri.B, world);
            var c = Vector3.Transform(tri.C, world);
            var center = (a + b + c) / 3f;
            var toEye = Vector3.Normalize(eye - center);
            var col = Toon.Shade(tri.Color.ToVector3() * t, Mesh.Normal(a, b, c), toEye, rim, fog ? Toon.FogAmount(center.Z) : 0f);
            Add(a, b, c, col);
        }
    }

    /// <summary>
    /// Adds a mesh in a single flat color. Used for the "inverted hull" outlines: a slightly
    /// inflated copy drawn with front faces culled, so only a thin dark rim shows around the object.
    /// </summary>
    public void AddFlat(Mesh mesh, in Matrix world, Color color)
    {
        foreach (var tri in mesh.Tris)
            Add(Vector3.Transform(tri.A, world), Vector3.Transform(tri.B, world), Vector3.Transform(tri.C, world), color);
    }

    public void Draw(GraphicsDevice device, Effect effect)
    {
        if (VertexCount == 0) return;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleList, Vertices, 0, TriangleCount);
        }
    }

    public VertexBuffer? ToVertexBuffer(GraphicsDevice device)
    {
        if (VertexCount == 0) return null;
        var vb = new VertexBuffer(device, VertexPositionColor.VertexDeclaration, VertexCount, BufferUsage.WriteOnly);
        vb.SetData(Vertices, 0, VertexCount);
        return vb;
    }
}
