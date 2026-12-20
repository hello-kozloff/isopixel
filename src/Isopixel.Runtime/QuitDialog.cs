using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace Isopixel.Runtime;

/// <summary>
/// The "Quit?" confirmation behind the <c>host.quit</c> action: the first press opens it, a second press (or Cancel) closes it, Enter or
/// the Quit button confirms. While <see cref="Enabled"/> is false (splash, smoke and automation runs) a press quits at once.
/// The modal captures keyboard and mouse, so the game reads neutral input behind it.
/// </summary>
internal sealed class QuitDialog
{
    /// <summary>Whether a quit press asks first; the host turns it on when an interactive world starts drawing.</summary>
    public bool Enabled { get; set; }

    public bool IsOpen { get; private set; }

    /// <summary>The user agreed to quit (or no question was needed).</summary>
    public bool Confirmed { get; private set; }

    /// <summary>The quit key went down: toggles the dialog, or confirms at once when it is not enabled.</summary>
    public void Press()
    {
        if (Enabled)
            IsOpen = !IsOpen;
        else
            Confirm();
    }

    public void Confirm()
    {
        IsOpen = false;
        Confirmed = true;
    }

    public void Cancel() => IsOpen = false;

    /// <summary>Draws the modal when it is open; call every frame, outside any ImGui window.</summary>
    public void Draw()
    {
        var shown = ImGui.IsPopupOpen("Quit?"u8);
        if (!IsOpen && !shown)
            return;
        if (!shown)
            ImGui.OpenPopup("Quit?"u8);

        ImGui.SetNextWindowPos(ImGui.GetIO().DisplaySize * 0.5f, ImGuiCond.Always, new float2(0.5f, 0.5f));
        if (!ImGui.BeginPopupModal("Quit?"u8, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings))
            return;
        ImGui.Text("Do you really want to quit?"u8);
        ImGui.Spacing();
        if (ImGui.Button("Quit (Enter)"u8, new float2(120f, 0f)) || (IsOpen && ImGui.IsKeyPressed(ImGuiKey.Enter, false)))
            Confirm();
        ImGui.SameLine();
        if (ImGui.Button("Cancel (Esc)"u8, new float2(120f, 0f)))
            Cancel();
        if (!IsOpen)
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
}
