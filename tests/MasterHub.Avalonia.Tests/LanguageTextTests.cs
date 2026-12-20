using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Localization;

namespace MasterHub.UiTests;

/// <summary>Texts built from keys that are not written next to a GetString call, and the colour of status messages.</summary>
public sealed class LanguageTextTests
{
    private static string Text(string key) => LocalizationService.Instance.GetString(key, "");

    [Fact]
    public void EverySymbolName_AndGroup_IsInTheTexts()
    {
        var names = KeyItemViewModel.CategorizedIcons.SelectMany(c => c.Icons.Select(i => i.Name).Prepend(c.Name))
            .Concat(KeyItemViewModel.PresetIcons.Select(i => i.Name))
            .Where(n => n.StartsWith("Glyph", StringComparison.Ordinal));

        Assert.DoesNotContain(names, n => Text(n).Length == 0);
    }

    [Fact]
    public void EveryStatusKey_Exists() =>
        Assert.DoesNotContain(StatusMessageTone.ErrorKeys.Concat(StatusMessageTone.ProgressKeys).Concat(StatusMessageTone.SuccessKeys),
            key => Text(key).Length == 0);

    [Fact]
    public void AMessageKeepsItsColour_WithWhatIsFilledIn()
    {
        Assert.Equal("#EF4444", StatusMessageTone.Color(string.Format(Text("Twitch_ClipFailed"), "x"), "#111111"));
        Assert.Equal("#111111", StatusMessageTone.Color(Text("Obs_Connecting"), "#111111"));
        Assert.Equal("#10B981", StatusMessageTone.Color(string.Format(Text("Twitch_ConnectedMsg"), "kanal"), "#111111"));
        Assert.Equal("#94A3B8", StatusMessageTone.Color(Text("Obs_SettingsSaved"), "#111111"));
    }
}
