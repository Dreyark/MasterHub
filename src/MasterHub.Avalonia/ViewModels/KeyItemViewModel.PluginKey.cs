namespace MasterHub.Avalonia.ViewModels;

/// <summary>What a Stream Deck plugin shows on its key, kept apart from what the user set up: nothing here is saved, except whose title it is.</summary>
public partial class KeyItemViewModel
{
    private string? _pluginTitle;
    private string _pluginInstance = "";

    /// <summary>The user typed the title of this plugin key, so it wins over the plugin's own. Saved with the key.</summary>
    public bool TitleTypedByUser { get; set; }

    /// <summary>The title the plugin set (<c>setTitle</c>); <c>null</c> = none, "" = the plugin wants no title.</summary>
    public string? PluginTitle
    {
        get => _pluginTitle;
        set
        {
            if (_pluginTitle == value) return;
            _pluginTitle = value;
            OnPropertyChanged(nameof(PluginTitle));
            OnPropertyChanged(nameof(DisplayTitle));
        }
    }

    /// <summary>The title drawn on the key: the user's own, or on a plugin key without one the plugin's.</summary>
    public string LabelTitle =>
        IsStreamDeckAction && PluginTitle != null && !(TitleTypedByUser && !string.IsNullOrEmpty(CustomTitle)) ? PluginTitle : CustomTitle;

    /// <summary>The user typed (or cleared) the title.</summary>
    private void TypeTitle(string? value)
    {
        string title = value ?? "";
        if (title == CustomTitle) return;   // a text box that only shows another key writes the same text back
        TitleTypedByUser = title.Length > 0;
        CustomTitle = title;
        OnPropertyChanged(nameof(DisplayTitle));
    }

    /// <summary>
    /// The key shows this plugin key from now on (its profile, page and action; "" = no plugin). When it is another one than before, the
    /// picture, title, state and marks the plugin sent for the old one go away. The same key loaded again (an edit) keeps them.
    /// </summary>
    internal void ShowPluginInstance(string instance)
    {
        if (_pluginInstance == instance) return;
        _pluginInstance = instance;

        SetPluginDynamicImage(null);
        PluginTitle = null;
        PluginStateIndex = 0;
        PluginStateImagePath = null;
        IsStreamDeckAlert = false;
        IsStreamDeckOk = false;
        if (instance.Length > 0) IsActiveToggleState = false;
    }
}
