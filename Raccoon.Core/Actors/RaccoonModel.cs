using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Raccoon.World;
using Raccoon.World.Voxels;

namespace Raccoon.Actors;

/// <summary>
/// The voxel raccoon, split into parts (body, head, four legs, four tail rings) that are animated in code
/// instead of rigged (docs/GAME_DESIGN.md, "Raccoon animation without rigging"): leg swing, body bob,
/// a sine-wave tail wag and squash and stretch, plus a low crouch while sneaking.
/// Placeholder model made in code at the world's voxel scale (16 voxels per tile); a MagicaVoxel model can replace each part later.
/// Local model space is in voxels: +Y up, +Z forward, origin between the feet.
/// </summary>
public sealed class RaccoonModel : IDisposable
{
    private sealed class Part
    {
        public required VoxelMesh Mesh;
        public Matrix Local = Matrix.Identity;
    }

    private const int TailSegments = 4;
    private const int LegHeight = 3;

    private readonly Part _body, _head;
    private readonly Part[] _legs = new Part[4];
    private readonly Part[] _tail = new Part[TailSegments];
    private static readonly Vector3[] LegMounts =
    {
        new(-2f, LegHeight, 2.5f), new(2f, LegHeight, 2.5f),     // front left, front right
        new(-2f, LegHeight, -2.5f), new(2f, LegHeight, -2.5f), // back left, back right
    };

    private float _stride, _time, _crouch, _blink = 2f;
    private bool _eyesClosed;
    private readonly VoxelMesh _headBlink;

    public RaccoonModel(GraphicsDevice device)
    {
        _body = new Part { Mesh = VoxelMesh.Build(device, BodyGrid(), new Vector3(3.5f, 0f, 4f), 1f) };
        _head = new Part { Mesh = VoxelMesh.Build(device, HeadGrid(blink: false), new Vector3(3.5f, 0f, 0f), 1f) };
        _headBlink = VoxelMesh.Build(device, HeadGrid(blink: true), new Vector3(3.5f, 0f, 0f), 1f);

        var legGrid = new VoxelGrid(2, LegHeight + 1, 2);
        legGrid.Fill(0, 0, 0, 2, LegHeight + 1, 2, Palette.FurDark);
        for (int i = 0; i < 4; i++)
            _legs[i] = new Part { Mesh = VoxelMesh.Build(device, legGrid, new Vector3(1f, LegHeight + 1, 1f), 1f) };

        for (int i = 0; i < TailSegments; i++)
        {
            int size = i < 2 ? 3 : 2;
            var g = new VoxelGrid(size, size, 2);
            byte ring = i == TailSegments - 1 ? Palette.FurDark : (i % 2 == 0 ? Palette.FurLight : Palette.FurDark);
            g.Fill(0, 0, 0, size, size, 2, ring);
            _tail[i] = new Part { Mesh = VoxelMesh.Build(device, g, new Vector3(size / 2f, size / 2f, 2f), 1f) };
        }
    }

    private static VoxelGrid BodyGrid()
    {
        var g = new VoxelGrid(7, 5, 8);
        g.Fill(0, 0, 0, 7, 5, 8, Palette.Fur);
        g.Fill(1, 0, 1, 6, 1, 7, Palette.Belly);
        g.Fill(3, 4, 0, 4, 5, 8, Palette.FurDark); // dark stripe down the back
        // Round the edges a little.
        foreach (int x in new[] { 0, 6 })
        foreach (int z in new[] { 0, 7 })
        {
            g[x, 4, z] = Palette.Empty;
            g[x, 0, z] = Palette.Empty;
        }
        return g;
    }

    private static VoxelGrid HeadGrid(bool blink)
    {
        var g = new VoxelGrid(7, 7, 7);
        g.Fill(0, 0, 0, 7, 5, 5, Palette.FurLight);
        g.Fill(3, 4, 0, 4, 5, 5, Palette.Fur);           // forehead stripe
        g.Fill(0, 2, 4, 7, 4, 5, Palette.Mask);          // bandit mask across the face
        g.Fill(0, 2, 1, 1, 4, 4, Palette.Mask);          // mask wraps around the sides
        g.Fill(6, 2, 1, 7, 4, 4, Palette.Mask);
        if (!blink)
        {
            g[1, 3, 4] = Palette.Eye; g[5, 3, 4] = Palette.Eye;
            g[2, 3, 4] = Palette.Nose; g[4, 3, 4] = Palette.Nose; // pupils
        }
        g.Fill(2, 0, 5, 5, 2, 7, Palette.Muzzle);         // snout
        g[3, 1, 6] = Palette.Nose;
        g.Fill(0, 5, 1, 2, 7, 3, Palette.FurDark);        // ears
        g.Fill(5, 5, 1, 7, 7, 3, Palette.FurDark);
        g[1, 5, 2] = Palette.Muzzle;
        g[5, 5, 2] = Palette.Muzzle;
        return g;
    }

    public void Update(float dt, RaccoonController raccoon)
    {
        _time += dt;
        float speed = raccoon.Velocity.Length();
        float moving = Math.Clamp(speed / RaccoonController.RunSpeed, 0f, 1f);
        // Stride follows distance travelled, so the feet don't slide.
        _stride += speed * dt * 9f;
        if (speed < 0.05f) _stride = MathHelper.Lerp(_stride, MathF.Round(_stride / MathF.PI) * MathF.PI, 1f - MathF.Exp(-10f * dt));

        float crouchTarget = raccoon.Gait == Gait.Sneak ? 1f : 0f;
        _crouch += (crouchTarget - _crouch) * (1f - MathF.Exp(-10f * dt));

        _blink -= dt;
        _eyesClosed = _blink < 0f;
        if (_blink < -0.12f) _blink = 2.5f + (MathF.Sin(_time * 12.9898f) * 0.5f + 0.5f) * 2.5f;

        float gaitAmount = MathF.Min(moving * 3f, 1f);
        float bob = MathF.Abs(MathF.Sin(_stride)) * 0.9f * gaitAmount + MathF.Sin(_time * 2.2f) * 0.15f * (1f - gaitAmount);
        float crouch = _crouch * 1.2f;

        // Squash and stretch: longer when running, flatter and wider when sneaking.
        float stretch = 1f + 0.08f * moving * MathF.Abs(MathF.Cos(_stride)) - 0.04f * _crouch;
        float squash = 1f - 0.06f * moving * MathF.Abs(MathF.Cos(_stride)) - 0.08f * _crouch;
        float widen = 1f + 0.06f * _crouch;
        float bodyY = LegHeight + bob - crouch;
        _body.Local = Matrix.CreateScale(widen, squash, stretch) * Matrix.CreateTranslation(0, bodyY, 0);

        // Head rides on the body with a little nod; held low and forward while sneaking.
        float nod = MathF.Sin(_stride * 2f) * 0.06f * gaitAmount - _crouch * 0.15f;
        _head.Local = Matrix.CreateRotationX(nod) * Matrix.CreateTranslation(0, bodyY + 2.5f * squash - _crouch * 0.8f, 3.6f * stretch);

        // Legs swing in diagonal pairs.
        float swing = MathF.Sin(_stride) * 0.75f * gaitAmount;
        for (int i = 0; i < 4; i++)
        {
            float phase = i is 0 or 3 ? 1f : -1f;
            var mount = LegMounts[i];
            mount.Y = bodyY + 1f;
            mount.Z *= stretch;
            _legs[i].Local = Matrix.CreateScale(1f, (mount.Y) / (LegHeight + 1f), 1f) * Matrix.CreateRotationX(swing * phase) * Matrix.CreateTranslation(mount);
        }

        // Tail: each ring follows the one before with a lag, so a sine wag travels down it.
        float wagSpeed = 4f + 6f * moving;
        float lift = 0.35f - 0.3f * moving - 0.2f * _crouch;
        var m = Matrix.CreateTranslation(0, bodyY + 3.5f * squash, -3.8f * stretch);
        for (int i = 0; i < TailSegments; i++)
        {
            float wag = MathF.Sin(_time * wagSpeed - i * 0.7f) * (0.12f + 0.06f * i) * (1f - 0.5f * moving);
            float pitch = i == 0 ? -lift : lift * 0.35f;
            var joint = Matrix.CreateRotationX(pitch) * Matrix.CreateRotationY(wag);
            _tail[i].Local = joint * m;
            m = Matrix.CreateTranslation(0, 0, -2f) * joint * m;
        }
    }

    public void Draw(GraphicsDevice device, BasicEffect effect, RaccoonController raccoon)
    {
        var world = Matrix.CreateScale(VoxelWorld.VoxelSize) * Matrix.CreateRotationY(raccoon.Yaw) *
                    Matrix.CreateTranslation(raccoon.Position.X, raccoon.GroundY, raccoon.Position.Y);

        void Draw(VoxelMesh mesh, Matrix local)
        {
            effect.World = local * world;
            mesh.Draw(device, effect);
        }

        foreach (var leg in _legs) Draw(leg.Mesh, leg.Local);
        Draw(_body.Mesh, _body.Local);
        Draw(_eyesClosed ? _headBlink : _head.Mesh, _head.Local);
        foreach (var t in _tail) Draw(t.Mesh, t.Local);
        effect.World = Matrix.Identity;
    }

    public void Dispose()
    {
        _body.Mesh.Dispose();
        _head.Mesh.Dispose();
        _headBlink.Dispose();
        foreach (var l in _legs) l.Mesh.Dispose();
        foreach (var t in _tail) t.Mesh.Dispose();
    }
}
