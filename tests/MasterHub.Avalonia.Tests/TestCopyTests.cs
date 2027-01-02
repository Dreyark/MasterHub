using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.Views.Window;
using MasterHub.Core.Actions;
using MasterHub.Core.Devices;
using MasterHub.Core.Devices.Virtual;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Models;
using MasterHub.Core.Profiles;
using MasterHub.Core.SystemControl;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace MasterHub.UiTests;

/// <summary>The test copy (W-13): what it is made of, and the window at work on its virtual deck.</summary>
public sealed class TestCopyTests
{
    [Fact]
    public void WhatReachesOutside_IsReplaced()
    {
        var services = new ServiceCollection();
        global::MasterHub.Avalonia.App.ConfigureTestCopy(services);

        Assert.Equal(typeof(VirtualDeck), services.Single(s => s.ServiceType == typeof(IMasterHubManager)).ImplementationType);
        Assert.Equal(typeof(NoStartupService), services.Single(s => s.ServiceType == typeof(IStartupService)).ImplementationType);
        Assert.Equal(typeof(NoTrayService), services.Single(s => s.ServiceType == typeof(ITrayService)).ImplementationType);
        Assert.Single(services, s => s.ServiceType == typeof(IStreamDeckPluginHost));
    }

    /// <summary>Nothing is created: this only proves that every service of the test copy finds what it asks for.</summary>
    [Fact]
    public void TheWholeSet_FitsTogether()
    {
        var services = new ServiceCollection();
        global::MasterHub.Avalonia.App.ConfigureServices(services);
        global::MasterHub.Avalonia.App.ConfigureTestCopy(services);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheTitleBar_SaysWhichWindowThisIs(bool testCopy)
    {
        string dir = Path.Combine(Path.GetTempPath(), "mh_testcopy_" + Guid.NewGuid().ToString("N"));
        try
        {
            var main = StudioShotTests.BuildMain(dir, MasterHub.Avalonia.Services.NavigationPage.Studio);
            main.IsTestCopy = testCopy;
            string text = MasterHub.Core.Localization.LocalizationService.Instance.GetString("Shell_TestCopy");
            bool shown = false;
            Shot.Render(new TitleBarView { DataContext = main }, "title_bar_" + (testCopy ? "test_copy" : "in_use"), 1000, 52,
                window => shown = window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text && t.IsEffectivelyVisible));
            Assert.Equal(testCopy, shown);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [AvaloniaFact]
    public void WithoutATray_TheWindowGoesToTheTaskbar_AndComesBack()
    {
        var window = new global::Avalonia.Controls.Window();
        using var tray = new NoTrayService();
        tray.Initialize(window);
        window.Show();
        tray.MinimizeToTray();
        Assert.True(window.IsVisible);   // hidden, nothing could bring it back
        Assert.Equal(global::Avalonia.Controls.WindowState.Minimized, window.WindowState);
        tray.RestoreFromTray();
        Assert.Equal(global::Avalonia.Controls.WindowState.Normal, window.WindowState);
        window.Close();
    }

    [AvaloniaFact]
    public void AKeyOfTheVirtualDeck_DoesItsAction_AndShowsItsPicture()
    {
        using var deck = new VirtualDeck();
        using var rig = new DeckRig(driver: deck);
        deck.DiscoverAndConnect();
        deck.StartPolling();
        DeckRig.Pump();
        rig.Pick(rig.Save("Test", new[]
        {
            new KeyAssignmentModel { Action = DeckActionType.MediaNext, CustomTitle = "Next", BackgroundColorHex = "#D01010" }
        }));
        rig.Canvas.Dial.DisplayWidget = DialWidgets.Clock;

        bool Shown()
        {
            using var picture = SKBitmap.Decode(deck.Picture());
            var corner = picture.GetPixel(20 + 8, 20 + 36);
            return corner.Red > 120 && corner.Green < 90;
        }
        Assert.True(DeckRig.PumpUntil(Shown), "the key never got its picture");

        bool DialLit()
        {
            using var picture = SKBitmap.Decode(deck.Picture());
            return Enumerable.Range(520, 240).Any(x => picture.GetPixel(x, picture.Height / 2).Red > 150);
        }
        Assert.True(DeckRig.PumpUntil(DialLit), "the dial never got its clock");
        Directory.CreateDirectory(Shot.Dir);
        File.WriteAllBytes(Path.Combine(Shot.Dir, "virtual_deck.png"), deck.Picture()!);

        var press = deck.PressAsync(VirtualButton.Key, 0, TimeSpan.FromMilliseconds(60));
        Assert.True(DeckRig.PumpUntil(() => press.IsCompleted && rig.System.Log("NextTrack").Count > 0), "the key did nothing");
        Assert.Single(rig.System.Log("NextTrack"));

        deck.Dispose();   // the last thing the deck reports still finds the profiles
        DeckRig.Pump();
    }
}
