using System.Text;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Localization;
using MasterHub.Core.Macros;
using MasterHub.Core.Media;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;

namespace MasterHub.Core.Tests;

/// <summary>What the app names itself (pages, folders, profiles, the back key) follows the language; what is saved already stays.</summary>
public sealed class DefaultNameTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_names_" + Guid.NewGuid().ToString("N"));
    private readonly SecretProtectionService _protection = new();

    /// <summary>Only for this test: nothing is written to the settings of the PC and no other test sees it.</summary>
    private static void Speak(string language) => LocalizationService.LanguageHere.Value = language;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Theory]
    [InlineData("en", "Page 1", "New folder", "Default", "New profile", "BACK", "New macro", "Nothing playing")]
    [InlineData("pl", "Strona 1", "Nowy folder", "Domyślny", "Nowy profil", "WRÓĆ", "Nowe makro", "Brak odtwarzania")]
    [InlineData("de", "Seite 1", "Neuer Ordner", "Standard", "Neues Profil", "ZURÜCK", null, "Keine Wiedergabe")]
    [InlineData("ja", "ページ 1", "新しいフォルダー", "既定", "新しいプロファイル", "戻る", null, "再生なし")]
    public void WhatTheAppCreates_IsNamedInItsLanguage(string language, string page, string folder, string first, string profile, string back, string? macro, string nothing)
    {
        Speak(language);
        var profiles = new ProfileService(_dir, _protection);

        Assert.Equal((first, page), (profiles.GetActiveProfile().Name, profiles.GetActiveProfile().Pages[0].Name));
        Assert.Equal(profile, profiles.CreateProfile("  ").Name);
        Assert.Equal(page.Replace('1', '4'), KeyPageModel.Create(3).Name);
        Assert.Equal(folder, new KeyFolderModel().Name);
        Assert.Equal(back, KeyFolderModel.Create("Games").Keys[0].CustomTitle);
        Assert.Equal(nothing, new NowPlayingInfo().DisplayText);
        if (macro != null) Assert.Equal(macro, new MacroDefinition().Name);
    }

    [Fact]
    public void SavedNames_AreNotTranslated()
    {
        Speak("pl");
        var created = new ProfileService(_dir, _protection).CreateProfile("");
        Speak("en");

        var saved = new ProfileService(_dir, _protection).GetAllProfiles().First(p => p.Id == created.Id);

        Assert.Equal(("Nowy profil", "Strona 1"), (saved.Name, saved.Pages[0].Name));
    }

    [Theory]
    [InlineData("Strona 2", "Strona 1")]       // the app spoke Polish when the page was made
    [InlineData("Page 12", "Page 1")]
    [InlineData("Seite 3", "Seite 1")]
    [InlineData("Página 3", "Página 1")]
    [InlineData("ページ 3", "ページ 1")]
    [InlineData("Strona główna", "Strona główna")]
    [InlineData("Page 2 – OBS", "Page 2 – OBS")]
    [InlineData("My Page 2", "My Page 2")]
    [InlineData("OBS", "OBS")]
    [InlineData("", "")]
    public void OnlyNumberedNames_FollowTheNumber_InTheirOwnLanguage(string name, string expected)
    {
        Speak("en");
        Assert.Equal(expected, DefaultNames.Renumbered(name, 1));
    }

    [Fact]
    public async Task RemovingAPageThroughTheApi_RenumbersAnOldPolishProfile()
    {
        Speak("en");
        var profiles = new ProfileService(_dir, _protection);
        var profile = profiles.GetActiveProfile();
        profile.Pages = new() { KeyPageModel.Create(0, "Strona 1"), KeyPageModel.Create(1, "Strona 2"), KeyPageModel.Create(2, "Strona 3"), KeyPageModel.Create(3, "OBS") };
        profiles.SaveProfile(profile);
        using var server = new LocalApiServer(profiles, _protection, options: new LocalApiOptions { PreferredPort = 0, BaseDirectory = _dir });
        server.Start();
        using var client = new LocalApiClient(ApiConnection.Read(_dir, _protection));

        await client.DeletePageAsync(profile.Id, 2);

        Assert.Equal(new[] { "Strona 1", "Strona 2", "OBS" }, profiles.GetActiveProfile().Pages.Select(p => p.Name));
    }

    [Fact]
    public void ProfileFileErrors_AreInTheLanguageOfTheApp()
    {
        Speak("de");
        var profiles = new ProfileService(_dir, _protection);
        string empty = Path.Combine(_dir, "empty.json"), broken = Path.Combine(_dir, "none.mhz");
        File.WriteAllText(empty, " ");

        Assert.StartsWith("Die Datei wurde nicht gefunden", Assert.Throws<FileNotFoundException>(() => profiles.ReadProfileFile(broken)).Message);
        Assert.Equal("Die Profildatei ist leer.", Assert.Throws<InvalidOperationException>(() => profiles.ReadProfileFile(empty)).Message);
    }

    [Fact]
    public void PaletteColours_HaveANameInEveryLanguage()
    {
        foreach (var language in new[] { "en", "pl", "de", "fr", "es", "ja" })
        {
            Speak(language);
            var names = ColorStudioHelper.CuratedPalette.Select(c => c.Name).ToList();
            Assert.DoesNotContain(names, n => n.StartsWith('#') || n.StartsWith("Swatch_"));
            Assert.Equal(names.Count, names.Distinct().Count());
        }
        Speak("en");
        Assert.Equal("Sky blue", ColorStudioHelper.CuratedPalette.First(c => c.Hex == "#38BDF8").Name);
    }
}
