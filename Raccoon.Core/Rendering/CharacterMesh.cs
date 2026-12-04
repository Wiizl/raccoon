using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace Raccoon.Rendering;

/// <summary>Vertex of a skinned character: position, normal, palette coordinate and up to four bone weights.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct CharacterVertex : IVertexType
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 TexCoord;
    public Byte4 Bones;
    public Vector4 Weights;

    public static readonly VertexDeclaration Declaration = new(
        new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
        new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
        new VertexElement(24, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
        new VertexElement(32, VertexElementFormat.Byte4, VertexElementUsage.BlendIndices, 0),
        new VertexElement(36, VertexElementFormat.Vector4, VertexElementUsage.BlendWeight, 0));

    VertexDeclaration IVertexType.VertexDeclaration => Declaration;
}

/// <summary>
/// A character's geometry on the GPU, uploaded once: one vertex buffer whose vertices are bound to bones, plus a texture
/// for their colors. Each frame only the bone matrices change (see <see cref="CharacterRenderer"/>), so the CPU cost is a
/// few dozen matrix multiplies, not rebuilding the mesh.
/// <para>
/// This is the same shape as a rigged model from Blender: a skinned mesh, a texture and a skeleton. The procedural raccoon
/// fills it with one rigid part per bone (<see cref="CharacterMeshBuilder"/>); a glTF/GLB loader would fill it with the
/// model's own vertices, joints, weights and texture, and the renderer stays the same.
/// </para>
/// </summary>
public sealed class CharacterMesh : IDisposable
{
    public required VertexBuffer Vertices { get; init; }
    public required Texture2D Texture { get; init; }
    public required int BoneCount { get; init; }
    /// <summary>
    /// Optional outline hull (the mesh pushed out along its normals), drawn with the same bones. Without it the renderer
    /// draws <see cref="Vertices"/> with separate outline bones, which suits rigid parts built from unit primitives.
    /// </summary>
    public VertexBuffer? OutlineVertices { get; init; }
    /// <summary>Bone weights each vertex uses: 1, 2 or 4.</summary>
    public int WeightsPerVertex { get; init; } = 1;
    public int TriangleCount => Vertices.VertexCount / 3;

    public void Dispose()
    {
        Vertices.Dispose();
        OutlineVertices?.Dispose();
        Texture.Dispose();
    }
}

/// <summary>Builds a <see cref="CharacterMesh"/> from rigid parts: each part is a <see cref="ToonMesh"/> in one color on its own bone.</summary>
public sealed class CharacterMeshBuilder
{
    private readonly List<CharacterVertex> _vertices = new();
    private readonly List<Color> _palette = new();
    private int _bones;

    /// <summary>Adds a part on a new bone and returns the bone's index.</summary>
    public int AddPart(ToonMesh mesh, Color color)
    {
        int bone = _bones++;
        if (bone >= SkinnedEffect.MaxBones) throw new InvalidOperationException($"A character can have at most {SkinnedEffect.MaxBones} parts.");
        int swatch = _palette.IndexOf(color);
        if (swatch < 0) { swatch = _palette.Count; _palette.Add(color); }
        for (int i = 0; i < mesh.Positions.Count; i++)
            _vertices.Add(new CharacterVertex
            {
                Position = mesh.Positions[i],
                Normal = mesh.Normals[i],
                TexCoord = new Vector2(swatch, 0.5f), // fixed up to the swatch center in Build, once the palette size is known
                Bones = new Byte4(bone, 0, 0, 0),
                Weights = new Vector4(1f, 0f, 0f, 0f),
            });
        return bone;
    }

    public int BoneCount => _bones;

    public CharacterMesh Build(GraphicsDevice device)
    {
        int n = _palette.Count;
        var vertices = _vertices.ToArray();
        for (int i = 0; i < vertices.Length; i++)
            vertices[i].TexCoord = new Vector2((vertices[i].TexCoord.X + 0.5f) / n, 0.5f);
        var buffer = new VertexBuffer(device, CharacterVertex.Declaration, vertices.Length, BufferUsage.WriteOnly);
        buffer.SetData(vertices);
        var texture = new Texture2D(device, n, 1);
        texture.SetData(_palette.ToArray());
        return new CharacterMesh { Vertices = buffer, Texture = texture, BoneCount = _bones };
    }
}
