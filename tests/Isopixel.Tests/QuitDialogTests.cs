using Isopixel.Runtime;

namespace Isopixel.Tests;

/// <summary>The quit confirmation's state: what a press of host.quit does, without ImGui.</summary>
public sealed class QuitDialogTests
{
    [Fact]
    public void APressAsksFirstAndASecondPressCancels()
    {
        var dialog = new QuitDialog { Enabled = true };
        dialog.Press();
        Assert.True(dialog.IsOpen);
        Assert.False(dialog.Confirmed);
        dialog.Press();
        Assert.False(dialog.IsOpen);
        Assert.False(dialog.Confirmed);
    }

    [Fact]
    public void ConfirmQuitsAndCancelDoesNot()
    {
        var dialog = new QuitDialog { Enabled = true };
        dialog.Press();
        dialog.Cancel();
        Assert.False(dialog.IsOpen);
        Assert.False(dialog.Confirmed);
        dialog.Press();
        dialog.Confirm();
        Assert.False(dialog.IsOpen);
        Assert.True(dialog.Confirmed);
    }

    [Fact]
    public void WithoutAnInteractiveWorldAPressQuitsAtOnce()
    {
        var dialog = new QuitDialog();
        dialog.Press();
        Assert.False(dialog.IsOpen);
        Assert.True(dialog.Confirmed);
    }
}
