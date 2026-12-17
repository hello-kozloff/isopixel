using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core;
using Isopixel.Runtime.Input;
using Isopixel.Sim;
using Isopixel.Modules.Items;

namespace Sample.Character;

/// <summary>
/// <c>grab</c> (G) picks up the nearest item within reach of the player, <c>drop</c> (H) drops the selected slot's stack, the <c>slot</c>
/// axis (comma and period) moves the selection. Also draws the inventory window. Actions are edge triggered (neutral while ImGui wants the keyboard).
/// </summary>
internal sealed class InventoryControls(InputMap input, EntitySimulation sim, ItemColumns stacks, EntityId player, Inventory inventory, ItemRegistry items)
{
    private const float REACH = 1.25f;

    private readonly InputButton _grab = input.Button("grab");
    private readonly InputButton _drop = input.Button("drop");
    private readonly InputAxis1 _slot = input.Axis1("slot");

    public int Selected { get; private set; }

    /// <summary>Last action, for the window.</summary>
    public string Message { get; private set; } = "";

    public void Update()
    {
        if (_grab.Pressed)
        {
            var item = ItemActions.PickUp(sim, stacks, player, inventory, REACH, out var taken);
            Message = item == ItemRegistry.NONE ? "nothing in reach, or no room" : $"picked up {taken} {items[item].Name}";
        }

        if (_drop.Pressed && inventory.ItemAt(Selected) != ItemRegistry.NONE)
        {
            var name = items[inventory.ItemAt(Selected)].Name;
            var dropped = ItemActions.Drop(sim, stacks, player, inventory, Selected, int.MaxValue);
            Message = $"dropped {dropped} {name}";
        }

        if (_slot.Step != 0)
            Selected = (Selected + _slot.Step + inventory.Slots) % inventory.Slots;
    }

    public void Draw()
    {
        ImGui.SetNextWindowPos(new float2(12, 640), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.85f);
        if (ImGui.Begin("Inventory"u8, ImGuiWindowFlags.AlwaysAutoResize))
        {
            for (var slot = 0; slot < inventory.Slots; slot++)
            {
                var item = inventory.ItemAt(slot);
                var marker = slot == Selected ? '>' : ' ';
                if (item == ItemRegistry.NONE)
                    ImGui.Text($"{marker} {slot + 1,2}: -");
                else
                    ImGui.Text($"{marker} {slot + 1,2}: {items[item].Name} x{inventory.AmountAt(slot)}");
            }

            ImGui.Text("G pick up, H drop selected, , and . select"u8);
            ImGui.Text($"{Message}");
        }

        ImGui.End();
    }
}
