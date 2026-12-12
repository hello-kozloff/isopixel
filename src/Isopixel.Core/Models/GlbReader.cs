using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

namespace Isopixel.Core.Models;

/// <summary>
/// Reads the subset of glTF 2.0 binary (.glb) the game needs: one skinned triangle mesh (all primitives of the first
/// mesh merged), POSITION, NORMAL, COLOR_0, JOINTS_0 and WEIGHTS_0, one skin, and LINEAR TRS animations.
/// Textures and materials are ignored (M3.5 draws vertex colors). Anything outside the subset fails loudly with a
/// <see cref="FormatException"/> rather than rendering wrong. Pure parsing: no I/O.
/// </summary>
public static class GlbReader
{
    private const uint MAGIC = 0x46546C67; // "glTF"
    private const uint CHUNK_JSON = 0x4E4F534A;
    private const uint CHUNK_BIN = 0x004E4942;

    private const int BYTE = 5120;
    private const int UNSIGNED_BYTE = 5121;
    private const int SHORT = 5122;
    private const int UNSIGNED_SHORT = 5123;
    private const int UNSIGNED_INT = 5125;
    private const int FLOAT = 5126;

    public static ModelData Parse(byte[] glb)
    {
        var (json, bin) = SplitChunks(glb);
        using var document = JsonDocument.Parse(json);
        var reader = new Context(document.RootElement, bin);
        return reader.Read();
    }

    private static (byte[] Json, byte[] Bin) SplitChunks(byte[] glb)
    {
        if (glb.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(glb) != MAGIC)
            throw new FormatException("Not a glb file (bad magic)");
        if (BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(4)) != 2)
            throw new FormatException("Only glTF version 2 is supported");

        byte[]? json = null;
        byte[] bin = [];
        var offset = 12;
        while (offset + 8 <= glb.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(offset));
            var type = BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(offset + 4));
            offset += 8;
            if (length < 0 || offset + length > glb.Length)
                throw new FormatException("Truncated glb chunk");
            if (type == CHUNK_JSON)
                json = glb.AsSpan(offset, length).ToArray();
            else if (type == CHUNK_BIN && bin.Length == 0)
                bin = glb.AsSpan(offset, length).ToArray();
            offset += length;
        }

        return (json ?? throw new FormatException("glb has no JSON chunk"), bin);
    }

    private sealed class Context(JsonElement root, byte[] bin)
    {
        public ModelData Read()
        {
            var (jointNodes, inverseBind) = ReadSkin();
            var nodeToJoint = new Dictionary<int, int>();
            for (var i = 0; i < jointNodes.Length; i++)
                nodeToJoint[jointNodes[i]] = i;

            var nodes = root.GetProperty("nodes");
            var parentOfNode = new Dictionary<int, int>();
            for (var n = 0; n < nodes.GetArrayLength(); n++)
            {
                if (!nodes[n].TryGetProperty("children", out var children))
                    continue;
                foreach (var child in children.EnumerateArray())
                    parentOfNode[child.GetInt32()] = n;
            }

            var count = jointNodes.Length;
            var names = new string[count];
            var parents = new int[count];
            var translation = new Vector3[count];
            var rotation = new Quaternion[count];
            var scale = new Vector3[count];
            for (var j = 0; j < count; j++)
            {
                var node = nodes[jointNodes[j]];
                names[j] = node.TryGetProperty("name", out var name) ? name.GetString() ?? $"joint{j}" : $"joint{j}";
                parents[j] = parentOfNode.TryGetValue(jointNodes[j], out var parentNode) && nodeToJoint.TryGetValue(parentNode, out var parentJoint) ? parentJoint : -1;
                if (parents[j] >= j)
                    throw new FormatException($"Joint '{names[j]}' comes before its parent: joints must be ordered parents first");
                ReadRestPose(node, out translation[j], out rotation[j], out scale[j]);
            }

            var (vertices, indices) = ReadMesh(count == 0);
            var clips = ReadAnimations(nodeToJoint);
            if (count == 0)
                return Static(vertices, indices);
            return new ModelData(vertices, indices, names, parents, translation, rotation, scale, inverseBind, clips);
        }

        private static ModelData Static(ModelVertex[] vertices, uint[] indices) =>
            new(vertices, indices, ["root"], [-1], [Vector3.Zero], [Quaternion.Identity], [Vector3.One], [Matrix4x4.Identity], []);

        private (int[] JointNodes, Matrix4x4[] InverseBind) ReadSkin()
        {
            if (!root.TryGetProperty("skins", out var skins) || skins.GetArrayLength() == 0)
                return ([], []);
            var skin = skins[0];
            var joints = skin.GetProperty("joints");
            var nodes = new int[joints.GetArrayLength()];
            for (var i = 0; i < nodes.Length; i++)
                nodes[i] = joints[i].GetInt32();

            var ibm = new Matrix4x4[nodes.Length];
            if (skin.TryGetProperty("inverseBindMatrices", out var accessor))
            {
                var floats = ReadFloats(accessor.GetInt32(), out var components);
                if (components != 16 || floats.Length != nodes.Length * 16)
                    throw new FormatException("inverseBindMatrices does not match the joint count");
                for (var i = 0; i < nodes.Length; i++)
                {
                    // glTF matrices are column-major column-vector, which has the memory layout of System.Numerics row-vector matrices.
                    var f = floats.AsSpan(i * 16, 16);
                    ibm[i] = new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]);
                }
            }
            else
            {
                Array.Fill(ibm, Matrix4x4.Identity);
            }

            return (nodes, ibm);
        }

        private static void ReadRestPose(JsonElement node, out Vector3 t, out Quaternion r, out Vector3 s)
        {
            t = Vector3.Zero;
            r = Quaternion.Identity;
            s = Vector3.One;
            if (node.TryGetProperty("matrix", out var matrix))
            {
                var m = new float[16];
                var i = 0;
                foreach (var value in matrix.EnumerateArray())
                    m[i++] = value.GetSingle();
                var numerics = new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
                if (!Matrix4x4.Decompose(numerics, out s, out r, out t))
                    throw new FormatException("Joint matrix cannot be decomposed into TRS");
                return;
            }

            if (node.TryGetProperty("translation", out var tv))
                t = new Vector3(tv[0].GetSingle(), tv[1].GetSingle(), tv[2].GetSingle());
            if (node.TryGetProperty("rotation", out var rv))
                r = Quaternion.Normalize(new Quaternion(rv[0].GetSingle(), rv[1].GetSingle(), rv[2].GetSingle(), rv[3].GetSingle()));
            if (node.TryGetProperty("scale", out var sv))
                s = new Vector3(sv[0].GetSingle(), sv[1].GetSingle(), sv[2].GetSingle());
        }

        private (ModelVertex[] Vertices, uint[] Indices) ReadMesh(bool unskinned)
        {
            if (!root.TryGetProperty("meshes", out var meshes) || meshes.GetArrayLength() == 0)
                throw new FormatException("glb has no mesh");

            var vertices = new List<ModelVertex>();
            var indices = new List<uint>();
            foreach (var primitive in meshes[0].GetProperty("primitives").EnumerateArray())
            {
                if (primitive.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4)
                    throw new FormatException("Only triangle lists are supported");

                var attributes = primitive.GetProperty("attributes");
                var positions = ReadFloats(attributes.GetProperty("POSITION").GetInt32(), out var pc);
                if (pc != 3)
                    throw new FormatException("POSITION must be VEC3");
                var count = positions.Length / 3;
                var normals = attributes.TryGetProperty("NORMAL", out var na) ? ReadFloats(na.GetInt32(), out _) : null;
                float[]? colors = null;
                var colorComponents = 0;
                if (attributes.TryGetProperty("COLOR_0", out var ca))
                    colors = ReadFloats(ca.GetInt32(), out colorComponents);
                uint[]? joints = null;
                float[]? weights = null;
                if (!unskinned && attributes.TryGetProperty("JOINTS_0", out var ja) && attributes.TryGetProperty("WEIGHTS_0", out var wa))
                {
                    joints = ReadUInts(ja.GetInt32(), out var jc);
                    weights = ReadFloats(wa.GetInt32(), out var wc);
                    if (jc != 4 || wc != 4)
                        throw new FormatException("JOINTS_0 and WEIGHTS_0 must be VEC4");
                }

                var baseVertex = vertices.Count;
                for (var v = 0; v < count; v++)
                {
                    var vertex = new ModelVertex
                    {
                        PositionX = positions[v * 3],
                        PositionY = positions[v * 3 + 1],
                        PositionZ = positions[v * 3 + 2],
                        NormalX = normals?[v * 3] ?? 0f,
                        NormalY = normals?[v * 3 + 1] ?? 1f,
                        NormalZ = normals?[v * 3 + 2] ?? 0f,
                        Color = colors is null ? 0xFFFFFFFF : PackColor(colors, v, colorComponents),
                        Weight0 = 1f,
                    };
                    if (joints is not null && weights is not null)
                    {
                        for (var k = 0; k < 4; k++)
                        {
                            if (joints[v * 4 + k] > 255)
                                throw new FormatException("Joint index above 255 is not supported");
                        }

                        vertex.Joints = joints[v * 4] | joints[v * 4 + 1] << 8 | joints[v * 4 + 2] << 16 | joints[v * 4 + 3] << 24;
                        var sum = weights[v * 4] + weights[v * 4 + 1] + weights[v * 4 + 2] + weights[v * 4 + 3];
                        var inv = sum > 1e-6f ? 1f / sum : 0f;
                        vertex.Weight0 = sum > 1e-6f ? weights[v * 4] * inv : 1f;
                        vertex.Weight1 = weights[v * 4 + 1] * inv;
                        vertex.Weight2 = weights[v * 4 + 2] * inv;
                        vertex.Weight3 = weights[v * 4 + 3] * inv;
                    }

                    vertices.Add(vertex);
                }

                if (primitive.TryGetProperty("indices", out var ia))
                {
                    foreach (var index in ReadUInts(ia.GetInt32(), out _))
                        indices.Add((uint)baseVertex + index);
                }
                else
                {
                    for (var v = 0; v < count; v++)
                        indices.Add((uint)(baseVertex + v));
                }
            }

            if (indices.Count % 3 != 0)
                throw new FormatException("Index count is not a multiple of 3");
            return (vertices.ToArray(), indices.ToArray());
        }

        private static uint PackColor(float[] colors, int vertex, int components)
        {
            static byte B(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
            var o = vertex * components;
            var a = components == 4 ? colors[o + 3] : 1f;
            return B(colors[o]) | (uint)B(colors[o + 1]) << 8 | (uint)B(colors[o + 2]) << 16 | (uint)B(a) << 24;
        }

        private ModelClip[] ReadAnimations(Dictionary<int, int> nodeToJoint)
        {
            if (!root.TryGetProperty("animations", out var animations))
                return [];

            var clips = new List<ModelClip>();
            var index = 0;
            foreach (var animation in animations.EnumerateArray())
            {
                var name = animation.TryGetProperty("name", out var n) ? n.GetString() ?? $"clip{index}" : $"clip{index}";
                var samplers = animation.GetProperty("samplers");
                var channels = new List<JointChannel>();
                var duration = 0f;
                foreach (var channel in animation.GetProperty("channels").EnumerateArray())
                {
                    var target = channel.GetProperty("target");
                    if (!target.TryGetProperty("node", out var nodeElement) || !nodeToJoint.TryGetValue(nodeElement.GetInt32(), out var joint))
                        continue; // animates something that is not a joint of the skin

                    var path = target.GetProperty("path").GetString() switch
                    {
                        "translation" => ChannelPath.Translation,
                        "rotation" => ChannelPath.Rotation,
                        "scale" => ChannelPath.Scale,
                        var other => throw new FormatException($"Clip '{name}': animating '{other}' is not supported"),
                    };
                    var sampler = samplers[channel.GetProperty("sampler").GetInt32()];
                    if (sampler.TryGetProperty("interpolation", out var interpolation) && interpolation.GetString() != "LINEAR")
                        throw new FormatException($"Clip '{name}': only LINEAR interpolation is supported");

                    var times = ReadFloats(sampler.GetProperty("input").GetInt32(), out _);
                    var values = ReadFloats(sampler.GetProperty("output").GetInt32(), out var components);
                    var expected = path == ChannelPath.Rotation ? 4 : 3;
                    if (components != expected || values.Length != times.Length * expected)
                        throw new FormatException($"Clip '{name}': channel data does not match its keyframes");
                    if (times.Length > 0)
                        duration = Math.Max(duration, times[^1]);
                    channels.Add(new JointChannel(joint, path, times, values));
                }

                clips.Add(new ModelClip(name, duration, channels.ToArray()));
                index++;
            }

            return clips.ToArray();
        }

        private float[] ReadFloats(int accessorIndex, out int components)
        {
            var a = Locate(accessorIndex);
            components = a.Components;
            var result = new float[a.Count * a.Components];
            for (var i = 0; i < a.Count; i++)
            {
                for (var c = 0; c < a.Components; c++)
                {
                    var o = a.Offset + i * a.Stride + c * a.ComponentSize;
                    result[i * a.Components + c] = a.ComponentType switch
                    {
                        FLOAT => BitConverter.ToSingle(bin, o),
                        UNSIGNED_BYTE => a.Normalized ? bin[o] / 255f : bin[o],
                        BYTE => a.Normalized ? Math.Max((sbyte)bin[o] / 127f, -1f) : (sbyte)bin[o],
                        UNSIGNED_SHORT => a.Normalized ? BitConverter.ToUInt16(bin, o) / 65535f : BitConverter.ToUInt16(bin, o),
                        SHORT => a.Normalized ? Math.Max(BitConverter.ToInt16(bin, o) / 32767f, -1f) : BitConverter.ToInt16(bin, o),
                        UNSIGNED_INT => BitConverter.ToUInt32(bin, o),
                        _ => throw new FormatException($"Unsupported component type {a.ComponentType}"),
                    };
                }
            }

            return result;
        }

        private uint[] ReadUInts(int accessorIndex, out int components)
        {
            var a = Locate(accessorIndex);
            components = a.Components;
            var result = new uint[a.Count * a.Components];
            for (var i = 0; i < a.Count; i++)
            {
                for (var c = 0; c < a.Components; c++)
                {
                    var o = a.Offset + i * a.Stride + c * a.ComponentSize;
                    result[i * a.Components + c] = a.ComponentType switch
                    {
                        UNSIGNED_BYTE => bin[o],
                        UNSIGNED_SHORT => BitConverter.ToUInt16(bin, o),
                        UNSIGNED_INT => BitConverter.ToUInt32(bin, o),
                        _ => throw new FormatException($"Index and joint data must be unsigned integers, found component type {a.ComponentType}"),
                    };
                }
            }

            return result;
        }

        private AccessorInfo Locate(int accessorIndex)
        {
            var accessor = root.GetProperty("accessors")[accessorIndex];
            if (accessor.TryGetProperty("sparse", out _))
                throw new FormatException("Sparse accessors are not supported");
            var componentType = accessor.GetProperty("componentType").GetInt32();
            var componentSize = componentType switch
            {
                BYTE or UNSIGNED_BYTE => 1,
                SHORT or UNSIGNED_SHORT => 2,
                UNSIGNED_INT or FLOAT => 4,
                _ => throw new FormatException($"Unsupported component type {componentType}"),
            };
            var components = accessor.GetProperty("type").GetString() switch
            {
                "SCALAR" => 1,
                "VEC2" => 2,
                "VEC3" => 3,
                "VEC4" => 4,
                "MAT4" => 16,
                var other => throw new FormatException($"Unsupported accessor type '{other}'"),
            };
            var count = accessor.GetProperty("count").GetInt32();
            var normalized = accessor.TryGetProperty("normalized", out var norm) && norm.GetBoolean();
            var offset = accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0;
            var stride = components * componentSize;
            if (accessor.TryGetProperty("bufferView", out var bv))
            {
                var view = root.GetProperty("bufferViews")[bv.GetInt32()];
                offset += view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0;
                if (view.TryGetProperty("byteStride", out var bs))
                    stride = bs.GetInt32();
            }

            if (offset + (long)(count - 1) * stride + components * componentSize > bin.Length)
                throw new FormatException("Accessor reads past the end of the binary chunk");
            return new AccessorInfo(offset, count, components, componentType, componentSize, stride, normalized);
        }

        private readonly record struct AccessorInfo(int Offset, int Count, int Components, int ComponentType, int ComponentSize, int Stride, bool Normalized);
    }
}
