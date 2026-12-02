using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.Rendering;

/// <summary>
/// Static low-poly geometry with toon shading baked into vertex colors, plus a dark outline hull.
/// Built on the CPU (safe off the main thread), then uploaded once; each mesh is two draw calls.
/// Triangles wind clockwise seen from outside (MonoGame's front face). The outline hull is drawn with
/// front faces culled, so only its back faces show as a thin dark rim around the object.
/// </summary>
public sealed class SceneMesh : IDisposable
{
    public static readonly Color OutlineColor = new(16, 16, 28);
    public const float OutlineWidth = 0.014f;

    private readonly List<VertexPositionColor> _main = new(), _outline = new();
    private VertexBuffer? _mainBuffer, _outlineBuffer;
    private int _mainTris, _outlineTris;
    private static readonly RasterizerState CullFrontFaces = new() { CullMode = CullMode.CullClockwiseFace };

    public int TriangleCount => (_main.Count + _outline.Count) / 3 + _mainTris + _outlineTris;

    // ---- Building ------------------------------------------------------------------------------

    /// <summary>A shaded triangle facing <paramref name="normal"/>.</summary>
    public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, Color color, bool lit = true) =>
        Add(_main, a, b, c, normal, lit ? Shade(color, normal) : color);

    /// <summary>A shaded quad (corners in loop order) facing <paramref name="normal"/>.</summary>
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Color color, bool lit = true)
    {
        var shaded = lit ? Shade(color, normal) : color;
        Add(_main, a, b, c, normal, shaded);
        Add(_main, a, c, d, normal, shaded);
    }

    /// <summary>Flat quad on the ground at height <paramref name="y"/>, colored per corner (NW, NE, SE, SW) for soft gradients.</summary>
    public void Ground(float x0, float z0, float x1, float z1, float y, Color nw, Color ne, Color se, Color sw)
    {
        Vector3 a = new(x0, y, z0), b = new(x1, y, z0), c = new(x1, y, z1), d = new(x0, y, z1);
        AddColored(_main, a, b, c, Vector3.Up, Shade(nw, Vector3.Up), Shade(ne, Vector3.Up), Shade(se, Vector3.Up));
        AddColored(_main, a, c, d, Vector3.Up, Shade(nw, Vector3.Up), Shade(se, Vector3.Up), Shade(sw, Vector3.Up));
    }

    public void Ground(float x0, float z0, float x1, float z1, float y, Color color) => Ground(x0, z0, x1, z1, y, color, color, color, color);

    /// <summary>Axis-aligned box. The bottom face is skipped (it sits on something).</summary>
    public void Box(Vector3 min, Vector3 max, Color color, bool outline = true, bool lit = true)
    {
        AddBoxFaces(_main, min, max, color, lit, skipBottom: true);
        if (outline)
            AddBoxFaces(_outline, min - new Vector3(OutlineWidth), max + new Vector3(OutlineWidth), OutlineColor, false, skipBottom: false);
    }

    /// <summary>Smooth ellipsoid (optionally rotated about Y) with per-vertex toon shading and a normal-pushed outline.</summary>
    public void Ellipsoid(ToonMesh sphere, Vector3 center, Vector3 radii, Color color, float yaw = 0f, bool outline = true)
    {
        var world = Matrix.CreateScale(radii) * Matrix.CreateRotationY(yaw) * Matrix.CreateTranslation(center);
        AddSmooth(sphere, world, color, outline);
    }

    /// <summary>Any smooth mesh placed with <paramref name="world"/>.</summary>
    public void AddSmooth(ToonMesh mesh, Matrix world, Color color, bool outline = true)
    {
        var normalMatrix = Matrix.Transpose(Matrix.Invert(world));
        for (int i = 0; i < mesh.Positions.Count; i++)
        {
            var p = Vector3.Transform(mesh.Positions[i], world);
            var n = Vector3.Normalize(Vector3.TransformNormal(mesh.Normals[i], normalMatrix));
            _main.Add(new VertexPositionColor(p, Shade(color, n)));
            if (outline) _outline.Add(new VertexPositionColor(p + n * OutlineWidth, OutlineColor));
        }
    }

    /// <summary>
    /// Gable roof over the rectangle [x0,x1]×[z0,z1] with its ridge running along X: two slopes, gable ends and
    /// a ridge cap. <paramref name="eaveY"/> is the height at the outer edges, <paramref name="ridgeY"/> at the top.
    /// </summary>
    public void GableRoof(float x0, float x1, float z0, float z1, float eaveY, float ridgeY, Color roof, Color gable, Color ridge)
    {
        float zc = (z0 + z1) / 2f;
        Vector3 nw = new(x0, eaveY, z0), ne = new(x1, eaveY, z0), sw = new(x0, eaveY, z1), se = new(x1, eaveY, z1);
        Vector3 rw = new(x0, ridgeY, zc), re = new(x1, ridgeY, zc);
        var northN = Vector3.Normalize(new Vector3(0, zc - z0, -(ridgeY - eaveY)));
        var southN = Vector3.Normalize(new Vector3(0, z1 - zc, ridgeY - eaveY));
        Quad(nw, ne, re, rw, northN, roof);
        Quad(sw, se, re, rw, southN, roof);
        Tri(nw, sw, rw, -Vector3.UnitX, gable);
        Tri(ne, se, re, Vector3.UnitX, gable);
        // Underside, so the overhang has thickness when seen from low down.
        Quad(nw, ne, se, sw, -Vector3.UnitY, new Color(roof.ToVector3() * 0.6f));

        // Outline: the same prism grown a little in every direction.
        float w = OutlineWidth * 1.5f;
        Vector3 onw = new(x0 - w, eaveY - w, z0 - w), one = new(x1 + w, eaveY - w, z0 - w);
        Vector3 osw = new(x0 - w, eaveY - w, z1 + w), ose = new(x1 + w, eaveY - w, z1 + w);
        Vector3 orw = new(x0 - w, ridgeY + w, zc), ore = new(x1 + w, ridgeY + w, zc);
        Add(_outline, onw, one, ore, northN, OutlineColor); Add(_outline, onw, ore, orw, northN, OutlineColor);
        Add(_outline, osw, ose, ore, southN, OutlineColor); Add(_outline, osw, ore, orw, southN, OutlineColor);
        Add(_outline, onw, osw, orw, -Vector3.UnitX, OutlineColor);
        Add(_outline, one, ose, ore, Vector3.UnitX, OutlineColor);
        Add(_outline, onw, one, ose, -Vector3.UnitY, OutlineColor); Add(_outline, onw, ose, osw, -Vector3.UnitY, OutlineColor);

        // Ridge cap.
        Box(new Vector3(x0 - 0.02f, ridgeY - 0.04f, zc - 0.05f), new Vector3(x1 + 0.02f, ridgeY + 0.03f, zc + 0.05f), ridge, outline: false);
    }

    // ---- GPU -----------------------------------------------------------------------------------

    public void Upload(GraphicsDevice device)
    {
        (_mainBuffer, _mainTris) = ToBuffer(device, _main);
        (_outlineBuffer, _outlineTris) = ToBuffer(device, _outline);
        _main.Clear();
        _outline.Clear();
    }

    /// <summary>Draws the outline then the surfaces. While see-through (<paramref name="alpha"/> &lt; 1) the outline is skipped.</summary>
    public void Draw(GraphicsDevice device, BasicEffect effect, float alpha = 1f)
    {
        bool solid = alpha > 0.99f;
        effect.World = Matrix.Identity;
        if (solid && _outlineBuffer != null)
        {
            device.BlendState = BlendState.Opaque;
            device.RasterizerState = CullFrontFaces;
            effect.Alpha = 1f;
            DrawBuffer(device, effect, _outlineBuffer, _outlineTris);
        }
        if (_mainBuffer != null)
        {
            // BasicEffect leaves vertex colors straight (not premultiplied), so blend non-premultiplied.
            device.BlendState = solid ? BlendState.Opaque : BlendState.NonPremultiplied;
            device.RasterizerState = RasterizerState.CullCounterClockwise;
            effect.Alpha = solid ? 1f : alpha;
            DrawBuffer(device, effect, _mainBuffer, _mainTris);
        }
        effect.Alpha = 1f;
        device.BlendState = BlendState.Opaque;
        device.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    private static void DrawBuffer(GraphicsDevice device, Effect effect, VertexBuffer buffer, int tris)
    {
        device.SetVertexBuffer(buffer);
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawPrimitives(PrimitiveType.TriangleList, 0, tris);
        }
    }

    private static (VertexBuffer?, int) ToBuffer(GraphicsDevice device, List<VertexPositionColor> verts)
    {
        if (verts.Count == 0) return (null, 0);
        var vb = new VertexBuffer(device, VertexPositionColor.VertexDeclaration, verts.Count, BufferUsage.WriteOnly);
        vb.SetData(verts.ToArray());
        return (vb, verts.Count / 3);
    }

    public void Dispose()
    {
        _mainBuffer?.Dispose();
        _outlineBuffer?.Dispose();
    }

    // ---- Helpers -------------------------------------------------------------------------------

    private static Color Shade(Color c, Vector3 n) => ToonBatch.Shade(c.ToVector3(), n, Vector3.Up, 0f);

    private static void Add(List<VertexPositionColor> list, Vector3 a, Vector3 b, Vector3 c, Vector3 normal, Color color) =>
        AddColored(list, a, b, c, normal, color, color, color);

    private static void AddColored(List<VertexPositionColor> list, Vector3 a, Vector3 b, Vector3 c, Vector3 normal, Color ca, Color cb, Color cc)
    {
        // Clockwise from outside: the right-handed cross product points inward.
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) > 0f)
        {
            (b, c) = (c, b);
            (cb, cc) = (cc, cb);
        }
        list.Add(new VertexPositionColor(a, ca));
        list.Add(new VertexPositionColor(b, cb));
        list.Add(new VertexPositionColor(c, cc));
    }

    private static void AddBoxFaces(List<VertexPositionColor> list, Vector3 min, Vector3 max, Color color, bool lit, bool skipBottom)
    {
        Vector3[] c =
        {
            new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, min.Y, max.Z), new(min.X, min.Y, max.Z),
            new(min.X, max.Y, min.Z), new(max.X, max.Y, min.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z),
        };
        void F(int a, int b, int d, int e, Vector3 n)
        {
            var col = lit ? Shade(color, n) : color;
            Add(list, c[a], c[b], c[d], n, col);
            Add(list, c[a], c[d], c[e], n, col);
        }
        F(4, 5, 6, 7, Vector3.Up);
        if (!skipBottom) F(0, 1, 2, 3, Vector3.Down);
        F(0, 1, 5, 4, -Vector3.UnitZ);
        F(3, 2, 6, 7, Vector3.UnitZ);
        F(0, 3, 7, 4, -Vector3.UnitX);
        F(1, 2, 6, 5, Vector3.UnitX);
    }
}
