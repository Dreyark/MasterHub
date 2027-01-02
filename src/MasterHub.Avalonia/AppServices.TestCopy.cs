using Microsoft.Extensions.DependencyInjection;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Devices;
using MasterHub.Core.Devices.Virtual;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.SystemControl;

namespace MasterHub.Avalonia;

/// <summary>What the test copy (<see cref="TestCopy"/>) has instead of the services that reach outside its own folder.</summary>
public partial class App
{
    /// <summary>Added after the ordinary services: the last registration of a type is the one in use.</summary>
    internal static void ConfigureTestCopy(IServiceCollection services)
    {
        services.AddSingleton<IMasterHubManager, VirtualDeck>();
        services.AddSingleton<IStartupService, NoStartupService>();
        services.AddSingleton<ITrayService, NoTrayService>();
        // the plugins of the Stream Deck software are left out: one that runs twice can disturb the app in use
        services.AddSingleton<IStreamDeckPluginHost>(_ => new StreamDeckPluginHost(TestCopy.PluginPort, AppFolder.At("plugins"), AppFolder.At("no-other-plugins")));
    }
}
