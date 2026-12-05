using Microsoft.Xna.Framework;
using Raccoon.Gameplay;
using Raccoon.Meta;
using Raccoon.World;

/// <summary>Fuse boxes on back walls (docs/GAME_DESIGN.md, "Fuse boxes"): where they go, and cutting the wires.</summary>
public class FuseBoxTests
{
    private static readonly Progression Config = Progression.Default;

    [Fact]
    public void SomeHousesGetABoxOnTheirBackWall()
    {
        int houses = 0, boxes = 0;
        for (int n = 1; n <= 40; n++)
        {
            var chunk = LevelGenerator.Generate(Config.Level(n));
            var spawn = chunk.FindObject("spawn")!.Value;
            var reached = LevelGenerator.Reachable(chunk, (int)spawn.X, (int)spawn.Y);
            foreach (var house in chunk.Houses)
            {
                houses++;
                if (house.FuseBox is not { } box) continue;
                boxes++;
                Assert.Equal(house.Id, box.HouseId);
                Assert.False(house.PowerCut);
                Assert.Equal(house.Id, chunk.HouseAt(box.Inside.X, box.Inside.Y));
                Assert.Equal(0, chunk.HouseAt(box.Outside.X, box.Outside.Y));
                // Back wall: the side away from the street, the opposite of where the front door opens.
                var fd = house.FrontDoor;
                int front = chunk.HouseAt(fd.X, fd.Y + 1) == 0 && chunk.SouthEdge(fd.X, fd.Y) is Edge.Door or Edge.LockedDoor ? 1 : -1;
                Assert.Equal(new Point(0, -front), box.Out);
                var edge = box.Out.Y < 0 ? chunk.NorthEdge(box.Inside.X, box.Inside.Y) : chunk.SouthEdge(box.Inside.X, box.Inside.Y);
                Assert.Equal(Edge.Wall, edge);
                // The raccoon can get to it.
                Assert.False(chunk.IsSolid(box.Outside.X, box.Outside.Y));
                Assert.True(reached[box.Outside.Y * chunk.Width + box.Outside.X], $"Level {n}: house {house.Id}'s fuse box is out of reach.");
            }
        }
        // "Some houses": neither none nor all.
        Assert.InRange(boxes, houses / 5, houses * 3 / 5);
    }

    [Fact]
    public void BoxesAreSeeded()
    {
        for (int n = 1; n <= 10; n++)
        {
            var a = LevelGenerator.Generate(Config.Level(n)).Houses.Select(h => h.FuseBox?.Inside).ToList();
            var b = LevelGenerator.Generate(Config.Level(n)).Houses.Select(h => h.FuseBox?.Inside).ToList();
            Assert.Equal(a, b);
        }
    }

    [Fact]
    public void HoldingTheButtonCutsTheWires()
    {
        var chunk = Enumerable.Range(1, 20).Select(n => LevelGenerator.Generate(Config.Level(n))).First(c => c.Houses.Any(h => h.FuseBox != null));
        var house = chunk.Houses.First(h => h.FuseBox != null);
        var noise = new NoiseSystem();
        var boxes = new FuseBoxes(chunk, noise);
        var at = house.FuseBox!.Front;
        int cut = 0;
        boxes.WiresCut += _ => cut++;

        // Out of reach: nothing happens.
        boxes.Update(at + new Vector2(3f, 0f), hold: true, 0.1f);
        Assert.Null(boxes.InReach);

        // Letting go early starts over.
        boxes.Update(at, hold: true, FuseBoxes.CutTime * 0.5f);
        Assert.Same(house.FuseBox, boxes.InReach);
        Assert.True(boxes.Working);
        for (int i = 0; i < 20; i++) boxes.Update(at, hold: false, 0.1f);
        Assert.Equal(0f, boxes.Progress);
        Assert.False(house.PowerCut);

        // Missing tool: holding does nothing.
        boxes.HasTool = _ => false;
        boxes.Update(at, hold: true, FuseBoxes.CutTime * 2f);
        Assert.False(house.PowerCut);
        boxes.HasTool = _ => true;

        float t = 0f;
        while (!house.PowerCut && t < FuseBoxes.CutTime + 1f)
        {
            boxes.Update(at, hold: true, 1f / 60f);
            t += 1f / 60f;
        }
        Assert.True(house.PowerCut);
        Assert.InRange(t, FuseBoxes.CutTime - 0.05f, FuseBoxes.CutTime + 0.05f);
        Assert.Equal(1, cut);
        Assert.True(noise.Hears(at + new Vector2(FuseBoxes.CutNoiseRadius - 0.1f, 0f), out _));

        // A cut box is done: no more button, no second cut.
        boxes.Update(at, hold: true, 1f);
        Assert.Null(boxes.InReach);
        Assert.Equal(1, cut);
    }
}
