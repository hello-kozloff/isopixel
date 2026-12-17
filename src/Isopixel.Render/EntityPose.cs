using Isopixel.Sim;

namespace Isopixel.Render;

/// <summary>
/// Presentation-only smoothing of 3D characters, per entity slot: the drawn yaw turns toward the 8-way facing at <see cref="TURN_RATE"/>
/// along the shorter way (a 180 degree turn takes 0.25 s instead of one frame), and a change of animation clip (walk to idle and back)
/// cross-fades from the last drawn pose, held still, to the new clip over <see cref="CROSSFADE_SECONDS"/>. The simulation is untouched,
/// so it stays deterministic. Slots are reset when they are reused (new generation). No allocation after construction.
/// </summary>
public sealed class EntityPose
{
    /// <summary>Turn speed of the drawn yaw in radians per second (720 degrees per second).</summary>
    public const float TURN_RATE = 4f * MathF.PI;

    public const float CROSSFADE_SECONDS = 0.15f;

    private readonly int[] _generation;
    private readonly bool[] _known;
    private readonly float[] _yaw;
    private readonly ushort[] _clip;
    private readonly int[] _fromFrame;
    private readonly float[] _fade;
    private readonly int[] _lastFrame;

    private readonly bool[] _drawn;

    /// <param name="defs">Entity definitions: only those with a body are posed.</param>
    /// <param name="capacity">Slots of the entity store.</param>
    public EntityPose(EntityDefRegistry defs, int capacity)
    {
        _drawn = EntityBodies.Drawn(defs);
        _generation = new int[capacity];
        _known = new bool[capacity];
        _yaw = new float[capacity];
        _clip = new ushort[capacity];
        _fromFrame = new int[capacity];
        _fade = new float[capacity];
        _lastFrame = new int[capacity];
    }

    /// <summary>Advances every live character's yaw and cross-fade by one frame.</summary>
    public void Step(EntityStore store, float deltaSeconds)
    {
        var turn = TURN_RATE * deltaSeconds;
        for (var i = 0; i < store.HighWater; i++)
        {
            if (!store.IsAliveAt(i) || !_drawn[store.Def[i]])
            {
                _known[i] = false;
                continue;
            }

            // Aiming turns the model to the exact cursor angle; otherwise to the 8-way facing.
            var aiming = store.Aiming[i] && (store.AimX[i] != 0f || store.AimY[i] != 0f);
            var target = aiming ? MathF.Atan2(store.AimY[i], store.AimX[i]) : ModelInstanceBuilder.YawOf(store.Facing[i]);
            if (!_known[i] || _generation[i] != store.GenerationAt(i))
            {
                _known[i] = true;
                _generation[i] = store.GenerationAt(i);
                _yaw[i] = target;
                _clip[i] = store.Clip[i];
                _fade[i] = 1f;
                continue;
            }

            var delta = Wrap(target - _yaw[i]);
            _yaw[i] = MathF.Abs(delta) <= turn ? target : Wrap(_yaw[i] + MathF.Sign(delta) * turn);
            if (store.Clip[i] != _clip[i])
            {
                _clip[i] = store.Clip[i];
                _fromFrame[i] = _lastFrame[i];
                _fade[i] = 0f;
            }
            else if (_fade[i] < 1f)
            {
                _fade[i] = MathF.Min(1f, _fade[i] + deltaSeconds / CROSSFADE_SECONDS);
            }
        }
    }

    /// <summary>The drawn yaw of a slot in radians.</summary>
    public float Yaw(int index) => _yaw[index];

    /// <summary>Whether the slot is cross-fading from an old pose: then <paramref name="fromFrame"/> is that pose and <paramref name="weight"/> the new clip's share.</summary>
    public bool Fading(int index, out int fromFrame, out float weight)
    {
        fromFrame = _fromFrame[index];
        weight = _fade[index];
        return _known[index] && _fade[index] < 1f;
    }

    /// <summary>Remembers the palette frame drawn for a slot, the pose a later clip change fades from.</summary>
    public void Drew(int index, int frame) => _lastFrame[index] = frame;

    private static float Wrap(float angle)
    {
        while (angle > MathF.PI)
            angle -= 2f * MathF.PI;
        while (angle <= -MathF.PI)
            angle += 2f * MathF.PI;
        return angle;
    }
}
