using Isopixel.Runtime.Input;

namespace Isopixel.Runtime.Probe;

/// <summary>
/// Keys and mouse buttons the probe holds down, over the real ones: <see cref="IsDown"/> is true when either holds the code. While anything
/// is injected the ImGui capture flags read false, so an injected key reaches the game even when a tool window has focus. A press lasts a
/// number of frames (counted after the input map read them, see <see cref="AfterRead"/>) or until <see cref="Release"/>.
/// </summary>
internal sealed class ProbeKeySource(IKeySource inner) : IKeySource
{
    /// <summary>Frames left per injected code; -1 holds until released.</summary>
    private readonly Dictionary<int, int> _held = [];
    private readonly List<int> _scratch = [];

    public bool KeyboardCaptured => _held.Count == 0 && inner.KeyboardCaptured;

    public bool MouseCaptured => _held.Count == 0 && inner.MouseCaptured;

    public bool IsDown(int code) => _held.ContainsKey(code) || inner.IsDown(code);

    public int HeldCount => _held.Count;

    public IEnumerable<KeyValuePair<int, int>> Held => _held;

    /// <summary>Holds <paramref name="code"/> for <paramref name="frames"/> frames (at least 1), or until released when negative.</summary>
    public void Hold(int code, int frames) => _held[code] = frames < 0 ? -1 : Math.Max(1, frames);

    public bool Release(int code) => _held.Remove(code);

    public void ReleaseAll() => _held.Clear();

    /// <summary>Counts down timed presses once the input map has read this frame; a press of N frames is seen down for exactly N updates.</summary>
    public void AfterRead()
    {
        if (_held.Count == 0)
            return;
        _scratch.Clear();
        foreach (var (code, frames) in _held)
        {
            if (frames > 0)
                _scratch.Add(code);
        }

        foreach (var code in _scratch)
        {
            var left = _held[code] - 1;
            if (left <= 0)
                _held.Remove(code);
            else
                _held[code] = left;
        }
    }
}
