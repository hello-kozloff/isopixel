using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core;
using Isopixel.Sim;
using Isopixel.Modules.Items;

namespace Sample.Character;

/// <summary>
/// G picks up the nearest item within reach of the player, H drops the selected slot's stack, comma and period move the selection.
/// Also draws the inventory window. Keys are edge triggered and ignored while ImGui wants the keyboard.
/// </summary>
internal sealed class InventoryControls(GlfwWindow window, EntitySimulation sim, ushort stackDef, EntityId player, Inventory inventory, ItemRegistry items)
{
    private const float REACH = 1.25f;

    private bool _grabDown;
    private bool _dropDown;
    private bool _moveDown;

    public int Selected { get; private set; }

    /// <summary>Last action, for the window.</summary>
    public string Message { get; private set; } = "";

    public void Update()
    {
        var wants = ImGui.GetIO().WantCaptureKeyboard;
        var grab = IsDown(GlfwKey.G) && !wants;
        if (grab && !_grabDown)
        {
            var item = ItemActions.PickUp(sim, stackDef, player, inventory, REACH, out var taken);
            Message = item == ItemRegistry.NONE ? "nothing in reach, or no room" : $"picked up {taken} {items[item].Name}";
        }

        _grabDown = grab;

        var drop = IsDown(GlfwKey.H) && !wants;
        if (drop && !_dropDown && inventory.ItemAt(Selected) != ItemRegistry.NONE)
        {
            var name = items[inventory.ItemAt(Selected)].Name;
            var dropped = ItemActions.Drop(sim, stackDef, player, inventory, Selected, int.MaxValue);
            Message = $"dropped {dropped} {name}";
        }

        _dropDown = drop;

        var move = (IsDown(GlfwKey.Period) ? 1 : 0) - (IsDown(GlfwKey.Comma) ? 1 : 0);
        if (move != 0 && !_moveDown && !wants)
            Selected = (Selected + move + inventory.Slots) % inventory.Slots;
        _moveDown = move != 0;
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

    private bool IsDown(GlfwKey key) => (int)window.GetKey(key) == Glfw.Constants.GLFW_PRESS;
}
