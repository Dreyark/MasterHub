using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace MasterHub.Core.Integrations.StreamDeck;

/// <summary>
/// Contexts of plugin keys. A context names one key <i>instance</i> (profile, page, place and action), not just a place on the
/// deck, so settings, titles and pictures a plugin sends late never land on the key that took the place of the old one.
/// It is made from those facts, so a key gets the same context every time its page comes back.
/// </summary>
public sealed partial class StreamDeckPluginHost
{
    /// <summary>Settings that arrived for a key that is not on the deck now (an inspector window left open, a plugin saving late).</summary>
    private readonly ConcurrentDictionary<string, string> _lateSettings = new();

    /// <summary>States (multi-state actions) of keys that are not on the deck now; a key is back in the state it was left in.</summary>
    private readonly ConcurrentDictionary<string, int> _hiddenStates = new();

    /// <summary>The context a key was pressed with, so its release goes to the same one even when the page changed in between.</summary>
    private readonly ConcurrentDictionary<int, string> _pressedContexts = new();

    public string KeyScope { get; set; } = "";

    internal static string ContextFor(string scope, int keyIndex, string pluginUuid, string actionUuid)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{scope}\n{pluginUuid.ToLowerInvariant()}\n{actionUuid.ToLowerInvariant()}"));
        return $"key_{keyIndex}_{Convert.ToHexString(hash, 0, 8).ToLowerInvariant()}";
    }

    /// <summary>The context of the action on a key; from now on it is the one the key answers to.</summary>
    private string Bind(int keyIndex, string pluginUuid, string actionUuid)
    {
        string context = ContextFor(KeyScope, keyIndex, pluginUuid, actionUuid);
        if (_keyToContextMap.TryGetValue(keyIndex, out var before))
        {
            if (before == context) return context;
            Unbind(keyIndex);
        }
        _keyStates.Set(keyIndex, _hiddenStates.TryRemove(context, out int state) ? state : 0, int.MaxValue);
        _keyToContextMap[keyIndex] = context;
        _contextToKeyMap[context] = keyIndex;
        return context;
    }

    private void Unbind(int keyIndex)
    {
        if (!_keyToContextMap.TryRemove(keyIndex, out var context)) return;
        _contextToKeyMap.TryRemove(context, out _);
        _hiddenStates[context] = _keyStates.Get(keyIndex);
    }

    /// <summary>The context for an event of a key, without taking the place of the key that is shown there now.</summary>
    private string ContextOf(int keyIndex, string pluginUuid, string actionUuid) =>
        _keyToContextMap.ContainsKey(keyIndex) ? ContextFor(KeyScope, keyIndex, pluginUuid, actionUuid) : Bind(keyIndex, pluginUuid, actionUuid);

    public void ForgetKey(int keyIndex, string pluginUuid, string actionUuid)
    {
        string context = ContextFor(KeyScope, keyIndex, pluginUuid, actionUuid);
        _lateSettings.TryRemove(context, out _);
        _hiddenStates.TryRemove(context, out _);
    }
}
