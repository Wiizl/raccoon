namespace Raccoon.World.Voxels;

/// <summary>
/// Dense 3D grid of voxels. Each cell holds a palette index (0 = empty). Axes: X east, Y up, Z south.
/// Used for both the static chunk world and the raccoon's body parts.
/// </summary>
public sealed class VoxelGrid
{
    public int SizeX { get; }
    public int SizeY { get; }
    public int SizeZ { get; }
    private readonly byte[] _cells;

    /// <summary>Raw cells, indexed (y * SizeZ + z) * SizeX + x. For the mesher's hot loop.</summary>
    internal byte[] Cells => _cells;

    /// <summary>One past the highest layer that holds any voxel.</summary>
    public int TopY()
    {
        int layer = SizeX * SizeZ;
        for (int y = SizeY - 1; y >= 0; y--)
            if (_cells.AsSpan(y * layer, layer).IndexOfAnyExcept((byte)0) >= 0)
                return y + 1;
        return 0;
    }

    public VoxelGrid(int sizeX, int sizeY, int sizeZ)
    {
        SizeX = sizeX;
        SizeY = sizeY;
        SizeZ = sizeZ;
        _cells = new byte[sizeX * sizeY * sizeZ];
    }

    public bool InBounds(int x, int y, int z) =>
        (uint)x < (uint)SizeX && (uint)y < (uint)SizeY && (uint)z < (uint)SizeZ;

    public byte this[int x, int y, int z]
    {
        get => InBounds(x, y, z) ? _cells[(y * SizeZ + z) * SizeX + x] : (byte)0;
        set { if (InBounds(x, y, z)) _cells[(y * SizeZ + z) * SizeX + x] = value; }
    }

    /// <summary>Fills the box [x0,x1) × [y0,y1) × [z0,z1), clipped to the grid.</summary>
    public void Fill(int x0, int y0, int z0, int x1, int y1, int z1, byte color)
    {
        x0 = Math.Max(x0, 0); y0 = Math.Max(y0, 0); z0 = Math.Max(z0, 0);
        x1 = Math.Min(x1, SizeX); y1 = Math.Min(y1, SizeY); z1 = Math.Min(z1, SizeZ);
        for (int y = y0; y < y1; y++)
        for (int z = z0; z < z1; z++)
        {
            int row = (y * SizeZ + z) * SizeX;
            for (int x = x0; x < x1; x++)
                _cells[row + x] = color;
        }
    }

    /// <summary>Fills an ellipsoid; <paramref name="pick"/> chooses each voxel's color (return 0 to leave it empty).</summary>
    public void Ellipsoid(float cx, float cy, float cz, float rx, float ry, float rz, Func<int, int, int, float, byte> pick)
    {
        for (int y = (int)MathF.Floor(cy - ry); y <= (int)MathF.Ceiling(cy + ry); y++)
        for (int z = (int)MathF.Floor(cz - rz); z <= (int)MathF.Ceiling(cz + rz); z++)
        for (int x = (int)MathF.Floor(cx - rx); x <= (int)MathF.Ceiling(cx + rx); x++)
        {
            float dx = (x + 0.5f - cx) / rx, dy = (y + 0.5f - cy) / ry, dz = (z + 0.5f - cz) / rz;
            float d = dx * dx + dy * dy + dz * dz;
            if (d > 1f || !InBounds(x, y, z)) continue;
            byte c = pick(x, y, z, d);
            if (c != 0) this[x, y, z] = c;
        }
    }

    /// <summary>Stable pseudo-random hash, so the same chunk always builds the same voxels.</summary>
    public static uint Hash(int x, int y, int z = 0)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177;
            return h ^ (h >> 16);
        }
    }
}
