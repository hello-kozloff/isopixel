using System.Text.Json;
using Isopixel.Core.Content;

namespace Isopixel.Sim;

/// <summary>One animation: sprite names played in order, each for <see cref="TicksPerFrame"/> simulation ticks.</summary>
public sealed record AnimationClip(string Name, string[] Frames, int TicksPerFrame, string? ModelClip, float RefSpeed);

/// <summary>
/// Animation clips from JSON: <c>{ "schema": 1, "clips": [ { "name", "fps", "frames": [sprite names], "modelClip"?, "refSpeed"? } ] }</c>.
/// <c>modelClip</c> names the clip of the 3D model that plays instead; <c>refSpeed</c> (tiles per second) is the movement speed that clip was authored for,
/// the renderer scales playback by speed / refSpeed so feet do not slide. Frame timing is
/// counted in simulation ticks (fps is rounded to whole ticks per frame), so animation state is deterministic.
/// </summary>
public sealed class AnimationSet
{
    private static readonly string[] _properties = ["name", "fps", "frames", "modelClip", "refSpeed"];

    private readonly AnimationClip[] _clips;
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);

    private AnimationSet(AnimationClip[] clips, string source)
    {
        _clips = clips;
        for (var i = 0; i < clips.Length; i++)
        {
            if (!_byName.TryAdd(clips[i].Name, i))
                throw new ContentException(source, "", $"duplicate clip name '{clips[i].Name}'");
        }
    }

    public int Count => _clips.Length;

    public AnimationClip this[int clip] => _clips[clip];

    /// <summary>Index of a clip, or -1 when there is none of that name.</summary>
    public int Find(string name) => _byName.TryGetValue(name, out var index) ? index : -1;

    public int IndexOf(string name) => _byName.TryGetValue(name, out var index) ? index : throw new KeyNotFoundException($"No clip named '{name}'");

    /// <summary>Index into the clip's frame list for a clip that has been playing for <paramref name="ticks"/> ticks.</summary>
    public int FrameAt(int clip, int ticks)
    {
        var c = _clips[clip];
        return ticks / c.TicksPerFrame % c.Frames.Length;
    }

    public static AnimationSet Parse(string json, string source, int tickRate)
    {
        using var document = JsonContent.Parse(json, source);
        var root = document.RootElement;
        JsonContent.RequireRoot(root, source, "clips");
        var clips = JsonContent.RequireArray(root, "clips", source);

        var result = new AnimationClip[clips.GetArrayLength()];
        var index = 0;
        foreach (var element in clips.EnumerateArray())
        {
            var entry = ContentException.EntryOf("clips", index);
            JsonContent.RequireObject(element, source, entry);
            var name = JsonContent.RequiredString(element, "name", source, entry);
            entry = ContentException.EntryOf("clips", index, name);
            JsonContent.RejectUnknown(element, source, entry, _properties);
            var fps = JsonContent.GetDouble(element, "fps", 0, source, entry);
            if (fps <= 0 || fps > tickRate)
                throw new ContentException(source, entry, $"fps must be in (0, {tickRate}]");
            if (!element.TryGetProperty("frames", out var framesElement) || framesElement.ValueKind != JsonValueKind.Array || framesElement.GetArrayLength() == 0)
                throw new ContentException(source, entry, "needs a non-empty 'frames' array");

            var frames = new string[framesElement.GetArrayLength()];
            var i = 0;
            foreach (var frame in framesElement.EnumerateArray())
            {
                frames[i++] = frame.ValueKind == JsonValueKind.String && frame.GetString() is { Length: > 0 } text
                    ? text
                    : throw new ContentException(source, entry, $"frame {i - 1} must be a sprite name");
            }

            var modelClip = JsonContent.OptionalString(element, "modelClip", null, source, entry);
            var refSpeed = JsonContent.GetFloat(element, "refSpeed", 0f, source, entry);
            if (refSpeed < 0f)
                throw new ContentException(source, entry, "refSpeed must not be negative");
            result[index++] = new AnimationClip(name, frames, Math.Max(1, (int)Math.Round(tickRate / fps)), modelClip, refSpeed);
        }

        return new AnimationSet(result, source);
    }
}
