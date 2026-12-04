using Microsoft.Xna.Framework;
using Raccoon.Rendering;

namespace Raccoon.Tests;

/// <summary>The embedded animal control GLB parses into a usable skinned mesh and skeleton (no graphics device needed).</summary>
public class GlbModelTests
{
    private static readonly GlbModel Model = GlbModel.FromResource("animal_control.glb");

    [Fact]
    public void HasSkeletonClipsAndTexture()
    {
        Assert.Equal(23, Model.Joints.Count);
        Assert.Contains(Model.Joints, j => j.Name == "Hips");
        Assert.Equal(new[] { "Alert", "Idle", "Run", "Walk" }, Model.Clips.Keys.Order());
        Assert.All(Model.Clips.Values, c => Assert.True(c.Duration > 0.5f && c.Channels.Count > 0));
        Assert.NotNull(Model.Image);
        Assert.Equal(1, Model.WeightsPerVertex);
        Assert.InRange(Model.TriangleCount, 500, 8000);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Idle")]
    [InlineData("Walk")]
    [InlineData("Run")]
    [InlineData("Alert")]
    public void PosedModelStandsOnTheGround(string? clip)
    {
        var bones = new Matrix[Model.Joints.Count];
        Model.Pose(clip, 0.37f, Matrix.Identity, bones);
        float minY = float.MaxValue, maxY = float.MinValue;
        foreach (var v in Model.Vertices)
        {
            var p = Vector3.Transform(v.Position, bones[(int)v.Bones.ToVector4().X]);
            minY = MathF.Min(minY, p.Y);
            maxY = MathF.Max(maxY, p.Y);
        }
        Assert.InRange(minY, -0.15f, 0.25f);   // feet (or the pole's loop) near the ground
        Assert.InRange(maxY, 1.4f, 1.95f);      // head about 1.8 m up
    }

    [Fact]
    public void RestPoseMatchesTheBindPose()
    {
        var bones = new Matrix[Model.Joints.Count];
        Model.Pose(null, 0f, Matrix.Identity, bones);
        foreach (var v in Model.Vertices.Take(200))
        {
            var p = Vector3.Transform(v.Position, bones[(int)v.Bones.ToVector4().X]);
            Assert.True(Vector3.Distance(p, v.Position) < 1e-3f);
        }
    }
}
