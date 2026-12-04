using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.Rendering;

/// <summary>
/// Draws skinned characters (the raccoon now; NPCs and imported 3D models later) entirely on the GPU with MonoGame's
/// built-in <see cref="SkinnedEffect"/>: the mesh is uploaded once and each frame only sends the bone matrices.
/// Two draw calls per character: a dark outline (inverted hull) and the lit surface.
/// <para>
/// Lighting mirrors <see cref="ToonBatch.Shade"/> (cool moonlight, bluish shadows, a little sky bounce, a cool edge light),
/// computed per pixel instead of baked per vertex on the CPU.
/// </para>
/// </summary>
public sealed class CharacterRenderer : IDisposable
{
    private static readonly Vector3 ShadowTint = new(0.55f, 0.55f, 0.7f);
    private static readonly Vector3 RimColor = new(0.78f, 0.84f, 1.0f);
    private static readonly RasterizerState CullFrontFaces = new() { CullMode = CullMode.CullClockwiseFace };

    private readonly SkinnedEffect _surface, _outline;
    private readonly Texture2D _white;

    public CharacterRenderer(GraphicsDevice device)
    {
        _white = new Texture2D(device, 1, 1);
        _white.SetData(new[] { Color.White });

        _surface = new SkinnedEffect(device) { WeightsPerVertex = 1, PreferPerPixelLighting = true, SpecularColor = Vector3.Zero };
        _surface.AmbientLightColor = ShadowTint;
        _surface.DirectionalLight0.Enabled = true;
        _surface.DirectionalLight0.Direction = -ToonBatch.LightDir;
        _surface.DirectionalLight0.DiffuseColor = (Vector3.One - ShadowTint) * 1.6f;
        _surface.DirectionalLight0.SpecularColor = Vector3.Zero;
        _surface.DirectionalLight1.Enabled = true;                 // sky bounce on surfaces facing up
        _surface.DirectionalLight1.Direction = Vector3.Down;
        _surface.DirectionalLight1.DiffuseColor = new Vector3(0.08f);
        _surface.DirectionalLight1.SpecularColor = Vector3.Zero;
        _surface.DirectionalLight2.Enabled = true;                 // edge light from behind, aimed at the camera each frame
        _surface.DirectionalLight2.DiffuseColor = RimColor * 0.22f;
        _surface.DirectionalLight2.SpecularColor = Vector3.Zero;

        _outline = new SkinnedEffect(device)
        {
            WeightsPerVertex = 1,
            Texture = _white,
            DiffuseColor = Vector3.Zero,
            AmbientLightColor = Vector3.Zero,
            SpecularColor = Vector3.Zero,
        };
        _outline.DirectionalLight0.Enabled = false;
        _outline.DirectionalLight1.Enabled = false;
        _outline.DirectionalLight2.Enabled = false;
    }

    /// <summary>
    /// Draws <paramref name="mesh"/> posed by <paramref name="bones"/> (world matrices). The outline pass uses
    /// <paramref name="outlineBones"/>: the same parts grown a little, or collapsed to hide a part's outline. A mesh with its
    /// own outline hull (<see cref="CharacterMesh.OutlineVertices"/>, e.g. a loaded <see cref="GlbModel"/>) can pass
    /// <paramref name="bones"/> for both.
    /// <paramref name="scene"/> supplies view, projection and fog so the character matches the world.
    /// <paramref name="brightness"/> scales the moonlight (the night's exposure, darker indoors); <paramref name="glow"/> is
    /// extra light from nearby lamps (see <see cref="LightPools.LightAt"/>).
    /// </summary>
    public void Draw(GraphicsDevice device, CharacterMesh mesh, Matrix[] bones, Matrix[] outlineBones, Color outlineColor, BasicEffect scene, Vector3 eye,
        Vector3 brightness, Vector3 glow)
    {
        _surface.AmbientLightColor = ShadowTint * brightness;
        _surface.DirectionalLight0.DiffuseColor = (Vector3.One - ShadowTint) * 1.6f * brightness;
        _surface.DirectionalLight1.DiffuseColor = new Vector3(0.08f) * brightness;
        _surface.DirectionalLight2.DiffuseColor = RimColor * 0.22f * brightness;
        _surface.EmissiveColor = glow;
        foreach (var e in new[] { _outline, _surface })
        {
            e.View = scene.View;
            e.Projection = scene.Projection;
            e.World = Matrix.Identity;
            e.FogEnabled = scene.FogEnabled;
            e.FogColor = scene.FogColor;
            e.FogStart = scene.FogStart;
            e.FogEnd = scene.FogEnd;
        }
        _outline.EmissiveColor = outlineColor.ToVector3();
        _surface.Texture = mesh.Texture;
        _surface.WeightsPerVertex = _outline.WeightsPerVertex = mesh.WeightsPerVertex;
        // Edge light travels from behind the character toward the camera, catching the silhouette.
        var center = bones.Length > 0 ? bones[0].Translation : Vector3.Zero;
        var toward = new Vector3(eye.X - center.X, 0f, eye.Z - center.Z);
        _surface.DirectionalLight2.Direction = toward.LengthSquared() > 1e-6f ? Vector3.Normalize(toward) : Vector3.Forward;

        device.BlendState = BlendState.Opaque;
        device.SamplerStates[0] = SamplerState.PointClamp;

        device.SetVertexBuffer(mesh.OutlineVertices ?? mesh.Vertices);
        _outline.SetBoneTransforms(mesh.OutlineVertices != null ? bones : outlineBones);
        device.RasterizerState = CullFrontFaces;
        _outline.CurrentTechnique.Passes[0].Apply();
        device.DrawPrimitives(PrimitiveType.TriangleList, 0, mesh.TriangleCount);

        device.SetVertexBuffer(mesh.Vertices);
        _surface.SetBoneTransforms(bones);
        device.RasterizerState = RasterizerState.CullCounterClockwise;
        _surface.CurrentTechnique.Passes[0].Apply();
        device.DrawPrimitives(PrimitiveType.TriangleList, 0, mesh.TriangleCount);

        device.SamplerStates[0] = SamplerState.LinearClamp;
    }

    /// <summary>
    /// Outline bone for a rigid part built from a unit primitive: the part grown by <paramref name="width"/> world units on
    /// each of its axes, so the outline is equally thick on big and small parts.
    /// </summary>
    public static Matrix Grow(in Matrix part, float width)
    {
        float sx = part.Right.Length(), sy = part.Up.Length(), sz = part.Backward.Length();
        if (sx < 1e-6f || sy < 1e-6f || sz < 1e-6f) return part;
        return Matrix.CreateScale(1f + width / sx, 1f + width / sy, 1f + width / sz) * part;
    }

    /// <summary>A bone that collapses its part to nothing (hidden).</summary>
    public static readonly Matrix Hidden = Matrix.CreateScale(0f);

    public void Dispose()
    {
        _surface.Dispose();
        _outline.Dispose();
        _white.Dispose();
    }
}
