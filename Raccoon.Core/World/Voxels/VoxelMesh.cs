using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.World.Voxels;

/// <summary>
/// A voxel grid turned into one GPU mesh. Hidden faces are removed and touching faces of the same color are
/// merged into larger quads (greedy meshing), so a whole chunk is a single draw call
/// (docs/GAME_DESIGN.md, "3D approach: Performance"). Face shading is baked into vertex colors.
/// </summary>
public sealed class VoxelMesh : IDisposable
{
    private VertexBuffer? _vertices;
    private IndexBuffer? _indices;
    private VertexPositionColor[]? _pendingVertices;
    private int[]? _pendingIndices;
    public int TriangleCount { get; private set; }

    /// <summary>
    /// Meshes the grid on the CPU. Safe to call off the main thread; call <see cref="Upload"/> on the main thread before drawing.
    /// </summary>
    /// <param name="origin">Voxel coordinate that maps to the model's local origin.</param>
    /// <param name="scale">World size of one voxel.</param>
    public static VoxelMesh Build(VoxelGrid grid, Vector3 origin, float scale)
    {
        var verts = new List<VertexPositionColor>();
        var idx = new List<int>();
        Greedy(grid, origin, scale, verts, idx);
        return new VoxelMesh { TriangleCount = idx.Count / 3, _pendingVertices = verts.ToArray(), _pendingIndices = idx.ToArray() };
    }

    /// <summary>Meshes and uploads in one go (for small models).</summary>
    public static VoxelMesh Build(GraphicsDevice device, VoxelGrid grid, Vector3 origin, float scale)
    {
        var mesh = Build(grid, origin, scale);
        mesh.Upload(device);
        return mesh;
    }

    /// <summary>Creates the GPU buffers from the meshed data (main thread only).</summary>
    public void Upload(GraphicsDevice device)
    {
        if (_pendingVertices is { Length: > 0 } v && _pendingIndices is { Length: > 0 } i)
        {
            _vertices = new VertexBuffer(device, typeof(VertexPositionColor), v.Length, BufferUsage.WriteOnly);
            _vertices.SetData(v);
            _indices = new IndexBuffer(device, IndexElementSize.ThirtyTwoBits, i.Length, BufferUsage.WriteOnly);
            _indices.SetData(i);
        }
        _pendingVertices = null;
        _pendingIndices = null;
    }

    public void Draw(GraphicsDevice device, Effect effect)
    {
        if (_vertices is null || _indices is null) return;
        device.SetVertexBuffer(_vertices);
        device.Indices = _indices;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, TriangleCount);
        }
    }

    /// <summary>Brightness per face direction: tops brightest, faces toward the camera (south) next, north faces darkest.</summary>
    private static float Shade(int axis, bool positive) => axis switch
    {
        1 => positive ? 1.0f : 0.45f,
        2 => positive ? 0.8f : 0.6f,
        _ => 0.68f,
    };

    private static void Greedy(VoxelGrid g, Vector3 origin, float scale, List<VertexPositionColor> verts, List<int> idx)
    {
        // Only mesh up to the highest occupied layer: most of a chunk's grid is empty air.
        int[] size = { g.SizeX, g.TopY(), g.SizeZ };
        if (size[1] == 0) return;
        var cells = g.Cells;
        int[] stride = { 1, g.SizeX * g.SizeZ, g.SizeX }; // index = x + y * stride[1] + z * stride[2]
        int[] x = new int[3];
        var du = new int[3];
        var dv = new int[3];

        for (int d = 0; d < 3; d++)
        {
            int u = (d + 1) % 3, v = (d + 2) % 3;
            int su = stride[u], sv = stride[v], sd = stride[d];
            int sizeU = size[u], sizeV = size[v], sizeD = size[d];
            var mask = new int[sizeU * sizeV];

            for (x[d] = -1; x[d] < sizeD;)
            {
                // Mask of visible faces between slice x[d] and x[d]+1: +color = face pointing +d, -color = pointing -d.
                bool hasA = x[d] >= 0, hasB = x[d] < sizeD - 1;
                int sliceBase = x[d] * sd;
                int n = 0;
                for (int j = 0; j < sizeV; j++)
                {
                    int rowBase = sliceBase + j * sv;
                    for (int i = 0; i < sizeU; i++)
                    {
                        int at = rowBase + i * su;
                        byte a = hasA ? cells[at] : (byte)0;
                        byte b = hasB ? cells[at + sd] : (byte)0;
                        mask[n++] = (a != 0) == (b != 0) ? 0 : a != 0 ? a : -b;
                    }
                }
                x[d]++;

                // Merge equal mask cells into rectangles.
                n = 0;
                for (int j = 0; j < size[v]; j++)
                {
                    for (int i = 0; i < size[u];)
                    {
                        int c = mask[n];
                        if (c == 0) { i++; n++; continue; }

                        int w = 1;
                        while (i + w < size[u] && mask[n + w] == c) w++;
                        int h = 1;
                        for (; j + h < size[v]; h++)
                        {
                            bool rowOk = true;
                            for (int k = 0; k < w; k++)
                                if (mask[n + k + h * size[u]] != c) { rowOk = false; break; }
                            if (!rowOk) break;
                        }

                        x[u] = i; x[v] = j;
                        Array.Clear(du); du[u] = w;
                        Array.Clear(dv); dv[v] = h;
                        EmitQuad(verts, idx, x, du, dv, d, c, origin, scale);

                        for (int l = 0; l < h; l++)
                        for (int k = 0; k < w; k++)
                            mask[n + k + l * size[u]] = 0;
                        i += w;
                        n += w;
                    }
                }
            }
        }
    }

    private static void EmitQuad(List<VertexPositionColor> verts, List<int> idx, int[] p, int[] du, int[] dv, int axis, int signedColor, Vector3 origin, float scale)
    {
        bool positive = signedColor > 0;
        byte colorIndex = (byte)Math.Abs(signedColor);
        var baseColor = Palette.Colors[colorIndex];
        float shade = Palette.IsLit(colorIndex) ? 1f : Shade(axis, positive);
        var color = new Color(baseColor.ToVector3() * shade);

        Vector3 V(int a0, int a1, int a2) => (new Vector3(a0, a1, a2) - origin) * scale;
        var v0 = V(p[0], p[1], p[2]);
        var v1 = V(p[0] + du[0], p[1] + du[1], p[2] + du[2]);
        var v2 = V(p[0] + du[0] + dv[0], p[1] + du[1] + dv[1], p[2] + du[2] + dv[2]);
        var v3 = V(p[0] + dv[0], p[1] + dv[1], p[2] + dv[2]);

        int start = verts.Count;
        verts.Add(new VertexPositionColor(v0, color));
        verts.Add(new VertexPositionColor(v1, color));
        verts.Add(new VertexPositionColor(v2, color));
        verts.Add(new VertexPositionColor(v3, color));
        // u × v points along +axis, so v0→v1→v2 is counter-clockwise seen from the + side.
        // MonoGame culls counter-clockwise triangles by default, so front faces must wind clockwise.
        if (positive)
        {
            idx.Add(start); idx.Add(start + 2); idx.Add(start + 1);
            idx.Add(start); idx.Add(start + 3); idx.Add(start + 2);
        }
        else
        {
            idx.Add(start); idx.Add(start + 1); idx.Add(start + 2);
            idx.Add(start); idx.Add(start + 2); idx.Add(start + 3);
        }
    }

    public void Dispose()
    {
        _vertices?.Dispose();
        _indices?.Dispose();
    }
}
