namespace Isopixel.World;

/// <summary>
/// What a viewer can see, cell by cell on one level: the engine's view of a line-of-sight field (a module's VisionField
/// implements it). Called per cell when the viewer changes cell, not per frame.
/// </summary>
public interface IVisibilityQuery
{
    /// <summary>False when there is no field (no viewer): callers fall back to their own reach rules.</summary>
    bool Enabled { get; }

    /// <summary>Level the field was computed on.</summary>
    int Level { get; }

    /// <summary>Whether the cell is in sight (true everywhere while not enabled).</summary>
    bool CanSee(int x, int y);
}
