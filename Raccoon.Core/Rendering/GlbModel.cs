using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace Raccoon.Rendering;

/// <summary>
/// A rigged, animated model read from a binary glTF (.glb), such as the ones made by the scripts in tools/blender.
/// Deliberately small: the first mesh's triangles, its skin (joints, weights, inverse bind matrices), the base color
/// texture (PNG/JPEG embedded in the GLB) and every animation's translation/rotation/scale channels.
/// No morph targets, cameras, lights, sparse accessors or external files.
/// <para>
/// This class is CPU-only (testable without a graphics device). <see cref="CreateMesh"/> uploads it as a
/// <see cref="CharacterMesh"/>, and <see cref="Pose"/> samples a clip into bone matrices for <see cref="CharacterRenderer"/>.
/// </para>
/// </summary>
public sealed class GlbModel
{
    public sealed class Joint
    {
        public required string Name { get; init; }
        public required int Parent { get; init; }          // index into Joints, or -1
        public required Matrix ParentBase { get; init; }   // global transform of non-joint ancestors above a root joint
        public Vector3 Translation, Scale;
        public Quaternion Rotation;
        public Matrix InverseBind;
    }

    public sealed class Channel
    {
        public required int Joint { get; init; }
        public required string Path { get; init; }          // translation, rotation or scale
        public required float[] Times { get; init; }
        public required float[] Values { get; init; }       // 3 or 4 floats per key
        public required bool Step { get; init; }
    }

    public sealed class Clip
    {
        public required string Name { get; init; }
        public required float Duration { get; init; }
        public required List<Channel> Channels { get; init; }
    }

    public required IReadOnlyList<Joint> Joints { get; init; }
    public required IReadOnlyDictionary<string, Clip> Clips { get; init; }
    /// <summary>Triangle list, front faces clockwise (MonoGame's convention; glTF is counter-clockwise).</summary>
    public required CharacterVertex[] Vertices { get; init; }
    public required byte[]? Image { get; init; }
    public required int WeightsPerVertex { get; init; }

    public int TriangleCount => Vertices.Length / 3;

    /// <summary>Loads a GLB that is embedded in this assembly as <c>Raccoon.Content.Models.&lt;file&gt;</c>.</summary>
    public static GlbModel FromResource(string file)
    {
        string resource = "Raccoon.Content.Models." + file;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
                           ?? throw new FileNotFoundException($"Embedded model {resource} not found.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return Parse(memory.ToArray());
    }

    public static GlbModel Parse(byte[] glb)
    {
        var span = glb.AsSpan();
        if (span.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(span) != 0x46546C67) throw new InvalidDataException("Not a GLB file.");
        int jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[12..]);
        using var doc = JsonDocument.Parse(glb.AsMemory(20, jsonLength));
        int binStart = 20 + jsonLength + 8;
        var bin = binStart <= glb.Length ? glb.AsMemory(binStart) : Memory<byte>.Empty;
        return new Reader(doc.RootElement, bin).Read();
    }

    // ------------------------------------------------------------------------------------------------------------------

    private sealed class Reader(JsonElement root, Memory<byte> bin)
    {
        public GlbModel Read()
        {
            var nodes = root.GetProperty("nodes");
            int nodeCount = nodes.GetArrayLength();
            var parentOf = Enumerable.Repeat(-1, nodeCount).ToArray();
            for (int n = 0; n < nodeCount; n++)
                if (nodes[n].TryGetProperty("children", out var children))
                    foreach (var c in children.EnumerateArray()) parentOf[c.GetInt32()] = n;

            int meshNode = Enumerable.Range(0, nodeCount).FirstOrDefault(n => nodes[n].TryGetProperty("mesh", out _), -1);
            if (meshNode < 0) throw new InvalidDataException("The GLB has no mesh.");
            var skin = nodes[meshNode].TryGetProperty("skin", out var s) ? root.GetProperty("skins")[s.GetInt32()] : (JsonElement?)null;

            // Skeleton
            var jointNodes = skin is { } sk ? sk.GetProperty("joints").EnumerateArray().Select(j => j.GetInt32()).ToArray() : Array.Empty<int>();
            var jointOfNode = new Dictionary<int, int>();
            for (int j = 0; j < jointNodes.Length; j++) jointOfNode[jointNodes[j]] = j;
            var inverseBinds = skin is { } sk2 && sk2.TryGetProperty("inverseBindMatrices", out var ibm) ? Floats(ibm.GetInt32()) : null;
            var joints = new List<Joint>();
            for (int j = 0; j < jointNodes.Length; j++)
            {
                int node = jointNodes[j];
                // Nearest ancestor that is a joint; non-joint ancestors (e.g. the armature object) become a fixed base.
                int p = parentOf[node];
                var baseMatrix = Matrix.Identity;
                while (p >= 0 && !jointOfNode.ContainsKey(p)) { baseMatrix *= LocalMatrix(nodes[p]); p = parentOf[p]; }
                var (t, r, sc) = LocalTrs(nodes[node]);
                joints.Add(new Joint
                {
                    Name = nodes[node].TryGetProperty("name", out var nm) ? nm.GetString() ?? $"joint{j}" : $"joint{j}",
                    Parent = p >= 0 ? jointOfNode[p] : -1,
                    ParentBase = baseMatrix,
                    Translation = t, Rotation = r, Scale = sc,
                    InverseBind = inverseBinds != null ? MatrixAt(inverseBinds, j * 16) : Matrix.Identity,
                });
            }
            if (joints.Count > SkinnedEffect.MaxBones) throw new InvalidDataException($"{joints.Count} joints; at most {SkinnedEffect.MaxBones} are supported.");
            // Parents must come before children so a pose can be computed in one pass.
            for (int j = 0; j < joints.Count; j++)
                if (joints[j].Parent >= j) throw new InvalidDataException("Joints must be listed parents first.");

            // Mesh
            var vertices = new List<CharacterVertex>();
            int maxWeights = 1;
            byte[]? image = null;
            var mesh = root.GetProperty("meshes")[nodes[meshNode].GetProperty("mesh").GetInt32()];
            foreach (var prim in mesh.GetProperty("primitives").EnumerateArray())
            {
                if (prim.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) continue; // triangles only
                var attr = prim.GetProperty("attributes");
                var pos = Floats(attr.GetProperty("POSITION").GetInt32());
                var nor = attr.TryGetProperty("NORMAL", out var na) ? Floats(na.GetInt32()) : null;
                var uv = attr.TryGetProperty("TEXCOORD_0", out var ua) ? Floats(ua.GetInt32()) : null;
                var jnt = attr.TryGetProperty("JOINTS_0", out var ja) ? Floats(ja.GetInt32()) : null;
                var wgt = attr.TryGetProperty("WEIGHTS_0", out var wa) ? Floats(wa.GetInt32()) : null;
                int count = pos.Length / 3;
                var indices = prim.TryGetProperty("indices", out var ia) ? Ints(ia.GetInt32()) : Enumerable.Range(0, count).ToArray();
                for (int i = 0; i + 2 < indices.Length; i += 3)
                    foreach (int k in new[] { indices[i], indices[i + 2], indices[i + 1] }) // flip winding
                    {
                        var w = wgt != null ? new Vector4(wgt[k * 4], wgt[k * 4 + 1], wgt[k * 4 + 2], wgt[k * 4 + 3]) : new Vector4(1, 0, 0, 0);
                        if (w.W > 0) maxWeights = Math.Max(maxWeights, 4);
                        else if (w.Z > 0) maxWeights = Math.Max(maxWeights, 3);
                        else if (w.Y > 0) maxWeights = Math.Max(maxWeights, 2);
                        vertices.Add(new CharacterVertex
                        {
                            Position = new Vector3(pos[k * 3], pos[k * 3 + 1], pos[k * 3 + 2]),
                            Normal = nor != null ? new Vector3(nor[k * 3], nor[k * 3 + 1], nor[k * 3 + 2]) : Vector3.Up,
                            TexCoord = uv != null ? new Vector2(uv[k * 2], uv[k * 2 + 1]) : Vector2.Zero,
                            Bones = jnt != null ? new Byte4(jnt[k * 4], jnt[k * 4 + 1], jnt[k * 4 + 2], jnt[k * 4 + 3]) : new Byte4(0, 0, 0, 0),
                            Weights = w,
                        });
                    }
                image ??= BaseColorImage(prim);
            }

            // Animations
            var clips = new Dictionary<string, Clip>();
            if (root.TryGetProperty("animations", out var animations))
                foreach (var anim in animations.EnumerateArray())
                {
                    var samplers = anim.GetProperty("samplers");
                    var channels = new List<Channel>();
                    float duration = 0f;
                    foreach (var ch in anim.GetProperty("channels").EnumerateArray())
                    {
                        var target = ch.GetProperty("target");
                        if (!target.TryGetProperty("node", out var tn) || !jointOfNode.TryGetValue(tn.GetInt32(), out int joint)) continue;
                        string path = target.GetProperty("path").GetString()!;
                        if (path is not ("translation" or "rotation" or "scale")) continue;
                        var sampler = samplers[ch.GetProperty("sampler").GetInt32()];
                        var times = Floats(sampler.GetProperty("input").GetInt32());
                        bool step = sampler.TryGetProperty("interpolation", out var ip) && ip.GetString() == "STEP";
                        if (sampler.TryGetProperty("interpolation", out ip) && ip.GetString() == "CUBICSPLINE")
                            throw new InvalidDataException("Cubic spline animation is not supported; export with linear interpolation.");
                        channels.Add(new Channel { Joint = joint, Path = path, Times = times, Values = Floats(sampler.GetProperty("output").GetInt32()), Step = step });
                        if (times.Length > 0) duration = MathF.Max(duration, times[^1]);
                    }
                    string name = anim.TryGetProperty("name", out var an) ? an.GetString() ?? $"clip{clips.Count}" : $"clip{clips.Count}";
                    clips[name] = new Clip { Name = name, Duration = duration, Channels = channels };
                }

            return new GlbModel { Joints = joints, Clips = clips, Vertices = vertices.ToArray(), Image = image, WeightsPerVertex = maxWeights };
        }

        private byte[]? BaseColorImage(JsonElement prim)
        {
            if (!prim.TryGetProperty("material", out var m)) return null;
            var material = root.GetProperty("materials")[m.GetInt32()];
            if (!material.TryGetProperty("pbrMetallicRoughness", out var pbr) || !pbr.TryGetProperty("baseColorTexture", out var bct)) return null;
            var texture = root.GetProperty("textures")[bct.GetProperty("index").GetInt32()];
            if (!texture.TryGetProperty("source", out var src)) return null;
            var img = root.GetProperty("images")[src.GetInt32()];
            return img.TryGetProperty("bufferView", out var bv) ? View(bv.GetInt32()).ToArray() : null;
        }

        private ReadOnlySpan<byte> View(int index)
        {
            var view = root.GetProperty("bufferViews")[index];
            int offset = view.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
            return bin.Span.Slice(offset, view.GetProperty("byteLength").GetInt32());
        }

        /// <summary>An accessor's components as floats (normalized integers are scaled to 0..1, other integers kept as is).</summary>
        private float[] Floats(int accessorIndex)
        {
            var acc = root.GetProperty("accessors")[accessorIndex];
            int count = acc.GetProperty("count").GetInt32();
            int comps = acc.GetProperty("type").GetString() switch
            {
                "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16,
                var t => throw new InvalidDataException($"Unsupported accessor type {t}."),
            };
            int type = acc.GetProperty("componentType").GetInt32();
            bool normalized = acc.TryGetProperty("normalized", out var nz) && nz.GetBoolean();
            int size = type switch { 5126 or 5125 => 4, 5123 or 5122 => 2, _ => 1 };
            var result = new float[count * comps];
            if (!acc.TryGetProperty("bufferView", out var bvi)) return result; // all zeros
            var view = root.GetProperty("bufferViews")[bvi.GetInt32()];
            var data = View(bvi.GetInt32());
            int start = acc.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0;
            int stride = view.TryGetProperty("byteStride", out var bs) ? bs.GetInt32() : comps * size;
            for (int i = 0; i < count; i++)
                for (int c = 0; c < comps; c++)
                {
                    var at = data[(start + i * stride + c * size)..];
                    result[i * comps + c] = type switch
                    {
                        5126 => BinaryPrimitives.ReadSingleLittleEndian(at),
                        5125 => BinaryPrimitives.ReadUInt32LittleEndian(at),
                        5123 => BinaryPrimitives.ReadUInt16LittleEndian(at) / (normalized ? 65535f : 1f),
                        5122 => normalized ? MathF.Max(BinaryPrimitives.ReadInt16LittleEndian(at) / 32767f, -1f) : BinaryPrimitives.ReadInt16LittleEndian(at),
                        5121 => at[0] / (normalized ? 255f : 1f),
                        5120 => normalized ? MathF.Max((sbyte)at[0] / 127f, -1f) : (sbyte)at[0],
                        _ => throw new InvalidDataException($"Unsupported component type {type}."),
                    };
                }
            return result;
        }

        private int[] Ints(int accessorIndex) => Floats(accessorIndex).Select(f => (int)f).ToArray();

        private static (Vector3, Quaternion, Vector3) LocalTrs(JsonElement node)
        {
            if (node.TryGetProperty("matrix", out var mx))
            {
                var m = MatrixAt(mx.EnumerateArray().Select(e => e.GetSingle()).ToArray(), 0);
                m.Decompose(out var sc, out var r, out var t);
                return (t, r, sc);
            }
            var tr = node.TryGetProperty("translation", out var tt) ? Vec(tt) : new float[] { 0, 0, 0 };
            var ro = node.TryGetProperty("rotation", out var rr) ? Vec(rr) : new float[] { 0, 0, 0, 1 };
            var s = node.TryGetProperty("scale", out var ss) ? Vec(ss) : new float[] { 1, 1, 1 };
            return (new Vector3(tr[0], tr[1], tr[2]), new Quaternion(ro[0], ro[1], ro[2], ro[3]), new Vector3(s[0], s[1], s[2]));
        }

        private static Matrix LocalMatrix(JsonElement node)
        {
            var (t, r, s) = LocalTrs(node);
            return Compose(t, r, s);
        }

        private static float[] Vec(JsonElement e) => e.EnumerateArray().Select(x => x.GetSingle()).ToArray();
    }

    /// <summary>glTF stores matrices column-major for column vectors: read in order, that is MonoGame's row-vector matrix.</summary>
    private static Matrix MatrixAt(float[] a, int o) => new(
        a[o], a[o + 1], a[o + 2], a[o + 3], a[o + 4], a[o + 5], a[o + 6], a[o + 7],
        a[o + 8], a[o + 9], a[o + 10], a[o + 11], a[o + 12], a[o + 13], a[o + 14], a[o + 15]);

    private static Matrix Compose(Vector3 t, Quaternion r, Vector3 s) =>
        Matrix.CreateScale(s) * Matrix.CreateFromQuaternion(r) * Matrix.CreateTranslation(t);

    // ------------------------------------------------------------------------------------------------------------------
    // Posing

    /// <summary>
    /// Samples <paramref name="clip"/> at <paramref name="time"/> seconds (looping) and writes the skinning matrices
    /// (inverse bind × joint × <paramref name="world"/>) into <paramref name="bones"/>. A null or unknown clip gives the
    /// rest pose. For a cross-fade, <paramref name="fromClip"/> at <paramref name="fromTime"/> is mixed in with weight
    /// <paramref name="fade"/> (1 = only the old clip, 0 = only the new one).
    /// </summary>
    public void Pose(string? clip, float time, in Matrix world, Matrix[] bones, string? fromClip = null, float fromTime = 0f, float fade = 0f)
    {
        int count = Joints.Count;
        Span<Vector3> t = stackalloc Vector3[count], s = stackalloc Vector3[count];
        Span<Quaternion> r = stackalloc Quaternion[count];
        SampleLocal(clip, time, t, r, s);
        if (fade > 0f)
        {
            Span<Vector3> t2 = stackalloc Vector3[count], s2 = stackalloc Vector3[count];
            Span<Quaternion> r2 = stackalloc Quaternion[count];
            SampleLocal(fromClip, fromTime, t2, r2, s2);
            float k = 1f - MathF.Min(fade, 1f);
            for (int j = 0; j < count; j++)
            {
                t[j] = Vector3.Lerp(t2[j], t[j], k);
                s[j] = Vector3.Lerp(s2[j], s[j], k);
                r[j] = Quaternion.Slerp(r2[j], r[j], k);
            }
        }

        Span<Matrix> global = stackalloc Matrix[count];
        for (int j = 0; j < count; j++)
        {
            var local = Compose(t[j], r[j], s[j]);
            var joint = Joints[j];
            global[j] = joint.Parent >= 0 ? local * global[joint.Parent] : local * joint.ParentBase;
            bones[j] = joint.InverseBind * global[j] * world;
        }
    }

    /// <summary>Each joint's local translation, rotation and scale in <paramref name="clip"/> at <paramref name="time"/> (looping).</summary>
    private void SampleLocal(string? clip, float time, Span<Vector3> t, Span<Quaternion> r, Span<Vector3> s)
    {
        for (int j = 0; j < Joints.Count; j++) { t[j] = Joints[j].Translation; r[j] = Joints[j].Rotation; s[j] = Joints[j].Scale; }
        if (clip == null || !Clips.TryGetValue(clip, out var c)) return;
        float at = c.Duration > 0 ? time % c.Duration : 0f;
        if (at < 0) at += c.Duration;
        foreach (var ch in c.Channels)
        {
            Sample(ch, at, out int k, out float u);
            int k1 = Math.Min(k + 1, ch.Times.Length - 1);
            switch (ch.Path)
            {
                case "translation": t[ch.Joint] = Vector3.Lerp(V3(ch.Values, k), V3(ch.Values, k1), u); break;
                case "scale": s[ch.Joint] = Vector3.Lerp(V3(ch.Values, k), V3(ch.Values, k1), u); break;
                default: r[ch.Joint] = Quaternion.Slerp(Q(ch.Values, k), Q(ch.Values, k1), u); break;
            }
        }
    }

    private static void Sample(Channel ch, float time, out int key, out float u)
    {
        var times = ch.Times;
        if (times.Length < 2 || time <= times[0]) { key = 0; u = 0f; return; }
        if (time >= times[^1]) { key = times.Length - 1; u = 0f; return; }
        int lo = 0, hi = times.Length - 1;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (times[mid] <= time) lo = mid; else hi = mid; }
        key = lo;
        u = ch.Step ? 0f : (time - times[lo]) / MathF.Max(times[hi] - times[lo], 1e-6f);
    }

    private static Vector3 V3(float[] v, int k) => new(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
    private static Quaternion Q(float[] v, int k) => new(v[k * 4], v[k * 4 + 1], v[k * 4 + 2], v[k * 4 + 3]);

    // ------------------------------------------------------------------------------------------------------------------
    // Upload

    /// <summary>
    /// Uploads the model as a <see cref="CharacterMesh"/>, with an outline hull: every vertex pushed out by
    /// <paramref name="outlineWidth"/> (model units) along the average normal of all faces at its position, so the hull
    /// has no cracks at hard edges.
    /// </summary>
    public CharacterMesh CreateMesh(GraphicsDevice device, float outlineWidth)
    {
        var buffer = new VertexBuffer(device, CharacterVertex.Declaration, Vertices.Length, BufferUsage.WriteOnly);
        buffer.SetData(Vertices);

        var smooth = new Dictionary<Vector3, Vector3>();
        foreach (var v in Vertices) smooth[v.Position] = smooth.GetValueOrDefault(v.Position) + v.Normal;
        var hull = new CharacterVertex[Vertices.Length];
        for (int i = 0; i < hull.Length; i++)
        {
            var v = Vertices[i];
            var n = smooth[v.Position];
            v.Position += (n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : v.Normal) * outlineWidth;
            hull[i] = v;
        }
        var outline = new VertexBuffer(device, CharacterVertex.Declaration, hull.Length, BufferUsage.WriteOnly);
        outline.SetData(hull);

        Texture2D texture;
        if (Image != null)
        {
            using var stream = new MemoryStream(Image);
            texture = Texture2D.FromStream(device, stream);
        }
        else
        {
            texture = new Texture2D(device, 1, 1);
            texture.SetData(new[] { Color.White });
        }
        return new CharacterMesh
        {
            Vertices = buffer, Texture = texture, BoneCount = Joints.Count, OutlineVertices = outline,
            WeightsPerVertex = WeightsPerVertex <= 1 ? 1 : WeightsPerVertex <= 2 ? 2 : 4,
        };
    }
}
