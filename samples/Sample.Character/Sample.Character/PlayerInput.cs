using Isopixel.Runtime.Input;

namespace Sample.Character;

/// <summary>
/// The <c>move</c> axis (WASD or arrows) moves the player in screen directions (up on screen is -x, -y in the world). <c>follow</c> (F)
/// toggles camera follow; with follow off the same keys pan the camera instead and the player stands still. With
/// <paramref name="automation"/> no action is read: Follow and Occlusion keep their values, Aim and Run stay off and the intent
/// comes only from <see cref="Scripted"/>.
/// </summary>
internal sealed class PlayerInput(InputMap input, bool automation = false)
{
    private readonly InputAxis2 _move = input.Axis("move");
    private readonly InputButton _run = input.Button("run");
    private readonly InputButton _aim = input.Button("aim");
    private readonly InputButton _follow = input.Button("follow");
    private readonly InputButton _occlusion = input.Button("occlusion");

    public bool Follow { get; set; } = true;

    /// <summary><c>occlusion</c> (O) toggles the see-through hole around the player (for comparing).</summary>
    public bool Occlusion { get; private set; } = true;

    public (float X, float Y) Intent { get; private set; }

    /// <summary>When set, replaces the keys as the movement intent (screen right, screen down), for scripted smoke runs.</summary>
    public (float Right, float Down)? Scripted { get; set; }

    /// <summary><c>aim</c> (Space) held: aiming (the player faces the cursor, the camera pans toward it).</summary>
    public bool Aim { get; private set; }

    /// <summary><c>run</c> (Shift) held: running instead of walking.</summary>
    public bool Run { get; private set; }

    public void Update()
    {
        if (automation)
        {
            Aim = false;
            Run = false;
            var (r, d) = Follow ? Scripted ?? default : default;
            Intent = (r + d, d - r);
            return;
        }

        if (_follow.Pressed)
            Follow = !Follow;
        if (_occlusion.Pressed)
            Occlusion = !Occlusion;

        Aim = Follow && _aim.Down;
        Run = Follow && _run.Down;
        if (!Follow)
        {
            Intent = default;
            return;
        }

        var right = _move.X;
        var down = _move.Y;
        if (Scripted is { } scripted)
            (right, down) = scripted;
        // Screen right is world (+1, -1), screen down is world (+1, +1).
        Intent = (right + down, down - right);
    }
}
