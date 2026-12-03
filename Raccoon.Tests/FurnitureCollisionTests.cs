using Microsoft.Xna.Framework;
using Raccoon.Actors;
using Raccoon.Gameplay;
using Raccoon.Meta;
using Raccoon.World;

/// <summary>Furniture blocks the raccoon where it is drawn, not across its whole tiles.</summary>
public class FurnitureCollisionTests
{
    [Fact]
    public void FootprintsStayInsideTheirTiles()
    {
        for (int n = 1; n <= 20; n++)
        {
            var chunk = LevelGenerator.Generate(Progression.Default.Level(n));
            foreach (var item in chunk.Furniture)
                foreach (var b in FurnitureShape.Footprint(chunk, item))
                {
                    Assert.True(b.MinX < b.MaxX && b.MinZ < b.MaxZ, $"{item.Kind} at {item.Rect} has an empty footprint.");
                    Assert.True(b.MinX >= item.Rect.X0 && b.MaxX <= item.Rect.X1 + 1 && b.MinZ >= item.Rect.Z0 && b.MaxZ <= item.Rect.Z1 + 1,
                        $"{item.Kind} at {item.Rect} sticks out of its tiles: {b}.");
                }
        }
    }

    [Fact]
    public void RaccoonWalksUpToTheFrontOfASofa()
    {
        // Find a sofa whose front faces an open floor tile, and walk straight at it from there.
        for (int n = 1; n <= 20; n++)
        {
            var chunk = LevelGenerator.Generate(Progression.Default.Level(n));
            foreach (var sofa in chunk.Furniture.Where(f => f.Kind == FurnitureKind.Sofa))
            {
                var wall = FurnitureShape.WallSide(chunk, sofa.Rect);
                var front = FurnitureShape.Footprint(chunk, sofa)[0];
                var r = sofa.Rect;
                // Middle of the sofa along the wall; the tile in front of it, away from the wall.
                int tx = wall.Dz != 0 ? (r.X0 + r.X1) / 2 : wall.Dx < 0 ? r.X1 + 1 : r.X0 - 1;
                int tz = wall.Dz != 0 ? (wall.Dz < 0 ? r.Z1 + 1 : r.Z0 - 1) : (r.Z0 + r.Z1) / 2;
                if (chunk.IsSolid(tx, tz) || chunk.HouseAt(tx, tz) == 0) continue;

                var start = new Vector2(tx + 0.5f, tz + 0.5f);
                var toward = new Vector2(wall.Dx, wall.Dz); // toward the wall the sofa is against
                var raccoon = new RaccoonController(chunk, start, new NoiseSystem());
                for (int i = 0; i < 180; i++) raccoon.Update(1f / 60f, toward, sneak: true);

                // It stops with its body against the sofa's front, not a tile edge away from it.
                float gap = wall switch
                {
                    (0, -1) => raccoon.Position.Y - RaccoonController.FootprintHalf - front.MaxZ,
                    (0, 1) => front.MinZ - (raccoon.Position.Y + RaccoonController.FootprintHalf),
                    (-1, 0) => raccoon.Position.X - RaccoonController.FootprintHalf - front.MaxX,
                    _ => front.MinX - (raccoon.Position.X + RaccoonController.FootprintHalf),
                };
                Assert.InRange(gap, -0.001f, 0.05f);
                return;
            }
        }
        Assert.Fail("No sofa with open floor in front of it in levels 1-20.");
    }
}
