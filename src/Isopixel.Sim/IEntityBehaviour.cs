namespace Isopixel.Sim;

/// <summary>
/// Rules a game binds by name to the entity definitions that name them (<c>"behaviour"</c>, see <see cref="EntitySimulation.BindBehaviour"/>):
/// called inside <see cref="EntitySimulation.Tick"/> for every live entity of those definitions, in index order, around its movement step.
/// Immobile definitions (item stacks) never reach a behaviour. Implementations must not allocate per call (the tick is allocation-free) and must be deterministic: their
/// only inputs are the simulation state, <see cref="EntitySimulation.TickNumber"/> and <see cref="EntitySimulation.Seed"/>.
/// </summary>
public interface IEntityBehaviour
{
    /// <summary>Before the entity moves: may set its intent (<see cref="EntityStore.MoveX"/>, <see cref="EntityStore.MoveY"/>).</summary>
    void BeforeMove(EntitySimulation sim, int index);

    /// <summary>After the entity moved and turned toward its aim; <paramref name="moved"/> says whether its position changed.</summary>
    void AfterMove(EntitySimulation sim, int index, bool moved);
}
