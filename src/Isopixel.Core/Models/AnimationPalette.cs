using System.Numerics;

namespace Isopixel.Core.Models;

/// <summary>
/// Every clip of a model pre-sampled at a fixed rate into skinning matrices (joint world * inverse bind), so the GPU
/// only looks poses up by frame index and blends two neighbours: no per-entity skeleton work on the CPU.
/// Matrix memory layout is what GLSL reads as <c>mat4</c> (see <see cref="GlbReader"/>).
/// </summary>
public sealed class AnimationPalette
{
    private readonly int[] _firstFrame;
    private readonly int[] _frameCount;

    private AnimationPalette(int jointCount, float fps, Matrix4x4[] matrices, int[] firstFrame, int[] frameCount)
    {
        JointCount = jointCount;
        Fps = fps;
        Matrices = matrices;
        _firstFrame = firstFrame;
        _frameCount = frameCount;
    }

    public int JointCount { get; }

    public float Fps { get; }

    /// <summary>Skinning matrices, <c>frame * JointCount + joint</c>.</summary>
    public Matrix4x4[] Matrices { get; }

    public int FrameTotal => Matrices.Length / Math.Max(1, JointCount);

    public int ClipCount => _firstFrame.Length;

    public int FramesOf(int clip) => _frameCount[clip];

    /// <summary>
    /// Finds the two frames to blend for a looping clip at <paramref name="seconds"/> (negative times clamp to the start).
    /// Frames are absolute indices into <see cref="Matrices"/> (times <see cref="JointCount"/>).
    /// </summary>
    public void Locate(int clip, double seconds, out int frameA, out int frameB, out float blend)
    {
        var count = _frameCount[clip];
        var position = Math.Max(0.0, seconds) * Fps;
        var whole = Math.Floor(position);
        blend = (float)(position - whole);
        var a = (int)(whole % count);
        frameA = _firstFrame[clip] + a;
        frameB = _firstFrame[clip] + (a + 1) % count;
    }

    public static AnimationPalette Build(ModelData model, float fps)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(fps, 0f);
        var joints = model.JointCount;
        var clips = Math.Max(1, model.Clips.Length);
        var firstFrame = new int[clips];
        var frameCount = new int[clips];
        var total = 0;
        for (var c = 0; c < clips; c++)
        {
            var duration = model.Clips.Length == 0 ? 0f : model.Clips[c].Duration;
            frameCount[c] = Math.Max(1, (int)MathF.Ceiling(duration * fps - 1e-4f));
            firstFrame[c] = total;
            total += frameCount[c];
        }

        var matrices = new Matrix4x4[total * joints];
        var translation = new Vector3[joints];
        var rotation = new Quaternion[joints];
        var scale = new Vector3[joints];
        var world = new Matrix4x4[joints];
        for (var c = 0; c < clips; c++)
        {
            for (var f = 0; f < frameCount[c]; f++)
            {
                Array.Copy(model.RestTranslation, translation, joints);
                Array.Copy(model.RestRotation, rotation, joints);
                Array.Copy(model.RestScale, scale, joints);
                if (model.Clips.Length > 0)
                {
                    var time = f / fps;
                    foreach (var channel in model.Clips[c].Channels)
                        Apply(channel, time, translation, rotation, scale);
                }

                for (var j = 0; j < joints; j++)
                {
                    var local = Matrix4x4.CreateScale(scale[j]) * Matrix4x4.CreateFromQuaternion(rotation[j]) * Matrix4x4.CreateTranslation(translation[j]);
                    world[j] = model.JointParents[j] < 0 ? local : local * world[model.JointParents[j]];
                    matrices[(firstFrame[c] + f) * joints + j] = model.InverseBind[j] * world[j];
                }
            }
        }

        return new AnimationPalette(joints, fps, matrices, firstFrame, frameCount);
    }

    private static void Apply(JointChannel channel, float time, Vector3[] translation, Quaternion[] rotation, Vector3[] scale)
    {
        var times = channel.Times;
        if (times.Length == 0)
            return;

        var hi = 0;
        while (hi < times.Length && times[hi] < time)
            hi++;
        var lo = Math.Max(0, hi - 1);
        hi = Math.Min(hi, times.Length - 1);
        var t = hi == lo || times[hi] <= times[lo] ? 0f : Math.Clamp((time - times[lo]) / (times[hi] - times[lo]), 0f, 1f);
        var v = channel.Values;
        switch (channel.Path)
        {
            case ChannelPath.Rotation:
                rotation[channel.Joint] = Quaternion.Normalize(Quaternion.Slerp(Quat(v, lo), Quat(v, hi), t));
                break;
            case ChannelPath.Translation:
                translation[channel.Joint] = Vector3.Lerp(Vec(v, lo), Vec(v, hi), t);
                break;
            default:
                scale[channel.Joint] = Vector3.Lerp(Vec(v, lo), Vec(v, hi), t);
                break;
        }
    }

    private static Quaternion Quat(float[] v, int key) => new(v[key * 4], v[key * 4 + 1], v[key * 4 + 2], v[key * 4 + 3]);

    private static Vector3 Vec(float[] v, int key) => new(v[key * 3], v[key * 3 + 1], v[key * 3 + 2]);
}
