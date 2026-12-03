using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Raccoon.World;

/// <summary>
/// Keeps only the part of the level near the raccoon in memory: the map is cut into square sectors, and each sector's
/// scenery is built (on a worker thread) when the raccoon comes within <see cref="LoadRadius"/> and thrown away again
/// beyond <see cref="UnloadRadius"/>. The gap between the two stops a sector from flickering in and out at the border.
/// <para>
/// The level data itself (<see cref="Chunk"/>: tiles, walls, houses) is small and stays loaded, so collision and
/// gameplay work everywhere. Only the expensive part, meshes on the GPU, streams. NPCs will use <see cref="IsActive"/>
/// to sleep when far away.
/// </para>
/// </summary>
public sealed class WorldStreamer : IDisposable
{
    public const int SectorSize = 16;
    /// <summary>Sectors closer than this (tiles, from the focus to the sector's nearest point) are loaded. Past the fog (30).</summary>
    public const float LoadRadius = 34f;
    public const float UnloadRadius = 46f;
    /// <summary>NPCs farther than this from the raccoon stop updating.</summary>
    public const float ActiveRadius = 40f;
    private const int UploadsPerFrame = 2;

    private sealed class Sector
    {
        public required TileRect Area;
        public Task<Scenery>? Build;
        public Scenery? Scenery;
        public bool Uploaded;
    }

    private readonly Chunk _chunk;
    private readonly int _columns, _rows;
    private readonly Sector[] _sectors;
    private readonly List<Scenery> _visible = new();
    private Vector2 _focus;

    public WorldStreamer(Chunk chunk)
    {
        _chunk = chunk;
        _columns = (chunk.Width + SectorSize - 1) / SectorSize;
        _rows = (chunk.Height + SectorSize - 1) / SectorSize;
        _sectors = new Sector[_columns * _rows];
        for (int r = 0; r < _rows; r++)
        for (int c = 0; c < _columns; c++)
            _sectors[r * _columns + c] = new Sector
            {
                Area = new TileRect(c * SectorSize, r * SectorSize, (c + 1) * SectorSize - 1, (r + 1) * SectorSize - 1),
            };
    }

    /// <summary>Loaded scenery, in a fixed order (row by row).</summary>
    public IReadOnlyList<Scenery> Visible => _visible;
    public int LoadedSectors => _visible.Count;
    public int TotalSectors => _sectors.Length;
    public int TriangleCount => _visible.Sum(s => s.TriangleCount);

    /// <summary>True while something at <paramref name="position"/> is close enough to the raccoon to simulate.</summary>
    public bool IsActive(Vector2 position) => Vector2.DistanceSquared(position, _focus) <= ActiveRadius * ActiveRadius;

    private static float Distance(Vector2 p, TileRect a)
    {
        float dx = MathF.Max(MathF.Max(a.X0 - p.X, 0f), p.X - (a.X1 + 1));
        float dz = MathF.Max(MathF.Max(a.Z0 - p.Y, 0f), p.Y - (a.Z1 + 1));
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Starts building sectors that came into range, uploads finished ones (a few per frame), and frees sectors out of range.
    /// With <paramref name="wait"/>, builds everything in range right now (first frame, screenshots).
    /// <paramref name="everything"/> loads the whole level (overview screenshots).
    /// </summary>
    public void Update(Vector2 focus, GraphicsDevice device, bool wait = false, bool everything = false)
    {
        _focus = focus;
        int uploads = 0, started = 0, dropped = 0;
        foreach (var s in _sectors)
        {
            float d = everything ? 0f : Distance(focus, s.Area);
            if (d <= LoadRadius && s.Build == null)
            {
                var chunk = _chunk;
                var area = s.Area;
                s.Build = Task.Run(() => new Scenery(chunk, area));
                started++;
            }
            else if (d > UnloadRadius && s.Build != null)
            {
                Unload(s);
                dropped++;
                continue;
            }

            if (s.Build != null && wait) s.Build.Wait();
            if (s.Build is { IsCompleted: true } && !s.Uploaded && (wait || uploads < UploadsPerFrame))
            {
                s.Scenery = s.Build.Result; // rethrows if the build failed
                s.Scenery.Upload(device);
                s.Uploaded = true;
                uploads++;
            }
        }

        _visible.Clear();
        foreach (var s in _sectors)
            if (s.Uploaded && s.Scenery != null)
                _visible.Add(s.Scenery);
        if (started > 0 || dropped > 0)
            Console.WriteLine($"Raccoon: streaming +{started} −{dropped} sectors at ({focus.X:0}, {focus.Y:0})");
    }

    private static void Unload(Sector s)
    {
        if (s.Uploaded) s.Scenery?.Dispose();
        else if (s.Build != null)
        {
            // Still building: drop the result when it arrives (it has no GPU buffers yet, so nothing to free).
            s.Build.ContinueWith(_ => { }, TaskScheduler.Default);
        }
        s.Build = null;
        s.Scenery = null;
        s.Uploaded = false;
    }

    public void UpdateFades(Vector2 raccoon, Vector2 camera, float dt)
    {
        foreach (var s in _visible) s.UpdateFades(raccoon, camera, dt);
    }

    public void Dispose()
    {
        foreach (var s in _sectors) Unload(s);
        _visible.Clear();
    }
}
