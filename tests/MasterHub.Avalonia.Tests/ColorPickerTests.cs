using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace MasterHub.UiTests;

/// <summary>Colours on the deck have no transparency, so the pickers offer no alpha control at all (not a dead one).</summary>
public sealed class ColorPickerTests
{
    [AvaloniaFact]
    public void TheOpenedPicker_HasNoAlphaSlider()
    {
        var picker = new ColorPicker { IsAlphaEnabled = false };
        var window = new Window { Width = 500, Height = 600, Content = picker };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var button = picker.GetVisualDescendants().OfType<DropDownButton>().Single();
        button.Flyout!.ShowAt(button);
        Dispatcher.UIThread.RunJobs();

        var content = Assert.IsAssignableFrom<Control>(Assert.IsType<Flyout>(button.Flyout).Content);
        var sliders = content.GetVisualDescendants().OfType<ColorSlider>().ToList();
        Assert.NotEmpty(sliders);   // the spectrum tab is there
        Assert.DoesNotContain(sliders, s => s.ColorComponent == ColorComponent.Alpha && s.IsEffectivelyVisible);
        window.Close();
    }
}
