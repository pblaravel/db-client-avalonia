using Avalonia.Input;
using BDClientPB.Infrastructure;

namespace BDClientPB.Tests.Ui;

public class ShortcutsTests
{
    [Fact]
    public void Hints_use_the_names_of_the_current_system()
    {
        var command = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        Assert.Equal(command + "S", Shortcuts.Text(Shortcuts.Save));
        Assert.Equal(command + "Enter", Shortcuts.Text(Shortcuts.Run));
        Assert.Equal("F5", Shortcuts.Text(new KeyGesture(Key.F5)));
    }
}
