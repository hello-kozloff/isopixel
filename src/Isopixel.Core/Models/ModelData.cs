using System.Numerics;
using System.Runtime.InteropServices;

namespace Isopixel.Core.Models;

/// <summary>
/// One skinned vertex as the model vertex shader reads it from a storage buffer (std430, 48 bytes). Color is RGBA8
/// in sRGB (R in the low byte); Joints packs four joint indices, one per byte. Layout must match <c>Shaders/model.vert</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = SIZE)]
public struct ModelVertex
{
    public const int SIZE = 48;

    public float PositionX;
    public float PositionY;
    public float PositionZ;
    public uint Color;
    public float NormalX;
    public float NormalY;
    public float NormalZ;
    public uint Joints;
    public float Weight0;
    public float Weight1;
    public float Weight2;
    public float Weight3;
}

public enum ChannelPath
{
    Translation,
    Rotation,
    Scale,
}

/// <summary>Keyframes of one joint property: <see cref="Values"/> holds 3 floats per key (translation, scale) or 4 (rotation xyzw).</summary>
public sealed record JointChannel(int Joint, ChannelPath Path, float[] Times, float[] Values);

public sealed record ModelClip(string Name, float Duration, JointChannel[] Channels);

/// <summary>
/// A skinned model as parsed from a glb: merged triangle mesh, joint hierarchy with rest pose, and animation clips.
/// Units are meters, Y up, the model faces +Z (glTF convention). Joints are ordered parents first.
/// </summary>
public sealed class ModelData
{
    public ModelData(
        ModelVertex[] vertices,
        uint[] indices,
        string[] jointNames,
        int[] jointParents,
        Vector3[] restTranslation,
        Quaternion[] restRotation,
        Vector3[] restScale,
        Matrix4x4[] inverseBind,
        ModelClip[] clips
    )
    {
        Vertices = vertices;
        Indices = indices;
        JointNames = jointNames;
        JointParents = jointParents;
        RestTranslation = restTranslation;
        RestRotation = restRotation;
        RestScale = restScale;
        InverseBind = inverseBind;
        Clips = clips;
    }

    public ModelVertex[] Vertices { get; }

    public uint[] Indices { get; }

    public string[] JointNames { get; }

    /// <summary>Parent joint index per joint, -1 for roots; always smaller than the joint's own index.</summary>
    public int[] JointParents { get; }

    public Vector3[] RestTranslation { get; }

    public Quaternion[] RestRotation { get; }

    public Vector3[] RestScale { get; }

    public Matrix4x4[] InverseBind { get; }

    public ModelClip[] Clips { get; }

    public int JointCount => JointNames.Length;

    public int ClipIndex(string name)
    {
        for (var i = 0; i < Clips.Length; i++)
        {
            if (string.Equals(Clips[i].Name, name, StringComparison.Ordinal))
                return i;
        }

        throw new KeyNotFoundException($"Model has no clip '{name}'");
    }
}
