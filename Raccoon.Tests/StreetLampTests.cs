using Raccoon.Meta;
using Raccoon.World;

/// <summary>Street lamps stand on the curb side of the sidewalks, and their posts are solid.</summary>
public class StreetLampTests
{
    [Fact]
    public void LampsStandOnSidewalksBesideTheRoad()
    {
        for (int n = 1; n <= 20; n++)
        {
            var chunk = LevelGenerator.Generate(Progression.Default.Level(n));
            Assert.True(chunk.StreetLamps.Count >= 4, $"Level {n} has only {chunk.StreetLamps.Count} street lamps.");
            foreach (var lamp in chunk.StreetLamps)
            {
                Assert.Equal(Ground.Sidewalk, chunk.GroundAt(lamp.TileX, lamp.TileZ));
                Assert.True(Chunk.IsRoad(chunk.GroundAt(lamp.TileX + lamp.Out.X, lamp.TileZ + lamp.Out.Y)), $"Lamp at {lamp.TileX},{lamp.TileZ} is not beside the road.");
                var boxes = new List<Box2>();
                chunk.CollisionBoxes(lamp.TileX, lamp.TileZ, boxes);
                Assert.Contains(boxes, b => b.MinX < lamp.Post.X && b.MaxX > lamp.Post.X && b.MinZ < lamp.Post.Y && b.MaxZ > lamp.Post.Y);
            }
        }
    }
}
