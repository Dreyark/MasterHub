using System;

namespace MasterHub.Core.Integrations.StreamDeck;

/// <summary>A plugin could not be installed or updated because another program holds its files. An installed version was kept.</summary>
public sealed class PluginInUseException(string pluginName) : Exception($"The files of the plugin '{pluginName}' are in use.")
{
    public string PluginName { get; } = pluginName;
}
