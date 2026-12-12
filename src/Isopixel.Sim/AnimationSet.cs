using System.Text.Json;

namespace Isopixel.Sim;

/// <summary>One animation: sprite names played in order, each for <see cref="TicksPerFrame"/> simulation ticks.</summary>
public sealed record AnimationClip(string Name, string[] Frames, int TicksPerFrame, string? ModelClip, float RefSpeed);

/// <summary>
/// Animation clips from JSON: <c>{ "clips": [ { "name", "fps", "frames": [sprite names], "modelClip"?, "refSpeed"? } ] }</c>.
/// <c>modelClip</c> names the clip of the 3D model that plays instead; <c>refSpeed</c> (tiles per second) is the movement speed that clip was authored for,
/// the renderer scales playback by speed / refSpeed so feet do not slide. Frame timing is
/// counted in simulation ticks (fps is rounded to whole ticks per frame), so animation state is deterministic.
/// </summary>
public sealed class AnimationSet
{
    private readonly AnimationClip[] _clips;
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);

    private AnimationSet(AnimationClip[] clips)
    {
        _clips = clips;
        for (var i = 0; i < clips.Length; i++)
        {
            if (!_byName.TryAdd(clips[i].Name, i))
                throw new FormatException($"Duplicate clip name '{clips[i].Name}'");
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

    public static AnimationSet Parse(string json, int tickRate)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("clips", out var clips) || clips.ValueKind != JsonValueKind.Array)
            throw new FormatException("Animation file needs a 'clips' array");

        var result = new AnimationClip[clips.GetArrayLength()];
        var index = 0;
        foreach (var element in clips.EnumerateArray())
        {
            var name = element.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrEmpty(name))
                throw new FormatException($"Clip #{index} has no name");
            var fps = element.TryGetProperty("fps", out var f) ? f.GetDouble() : 0;
            if (fps <= 0 || fps > tickRate)
                throw new FormatException($"Clip '{name}': fps must be in (0, {tickRate}]");
            if (!element.TryGetProperty("frames", out var framesElement) || framesElement.GetArrayLength() == 0)
                throw new FormatException($"Clip '{name}' has no frames");

            var frames = new string[framesElement.GetArrayLength()];
            var i = 0;
            foreach (var frame in framesElement.EnumerateArray())
                frames[i++] = frame.GetString() ?? throw new FormatException($"Clip '{name}' has a null frame");
            var modelClip = element.TryGetProperty("modelClip", out var mc) ? mc.GetString() : null;
            var refSpeed = element.TryGetProperty("refSpeed", out var rs) ? rs.GetSingle() : 0f;
            if (refSpeed < 0f)
                throw new FormatException($"Clip '{name}': refSpeed must not be negative");
            result[index++] = new AnimationClip(name, frames, Math.Max(1, (int)Math.Round(tickRate / fps)), modelClip, refSpeed);
        }

        return new AnimationSet(result);
    }
}
