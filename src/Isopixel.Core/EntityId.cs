namespace Isopixel.Core;

/// <summary>
/// Stable entity handle: slot index plus a generation that changes when the slot is reused, so a stale id never
/// refers to a different, newer entity.
/// </summary>
public readonly record struct EntityId(int Index, int Generation)
{
    public static EntityId None => new(-1, 0);

    public bool IsNone => Index < 0;
}
