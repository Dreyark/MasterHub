using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Monitoring;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>An entry of the "source" list of a live-value key.</summary>
public sealed record LiveSourceOption(LiveValueSourceKind Kind, string Name)
{
    public override string ToString() => Name;
}

/// <summary>An entry of the list "what about OBS".</summary>
public sealed record ObsStatOption(ObsStat Stat, string Name)
{
    public override string ToString() => Name;
}

/// <summary>An entry of the list "what about this computer".</summary>
public sealed record PcStatOption(PcStat Stat, string Name)
{
    public override string ToString() => Name;
}

/// <summary>What shows a live value: a key, or the dial.</summary>
public interface ILiveValueOwner
{
    LiveValueSettings LiveSettings { get; }

    /// <summary>The value stands on the dial: a ring instead of a coloured key, and a press has its own job.</summary>
    bool IsDial { get; }

    void OnLiveSettingsChanged();
}

/// <summary>Edits the <see cref="LiveValueSettings"/> of one key or of the dial (the inspector section binds to it).</summary>
public sealed partial class LiveValueEditor : ObservableObject
{
    private readonly ILiveValueOwner _owner;

    public LiveValueEditor(ILiveValueOwner owner) => _owner = owner;

    private LiveValueSettings Model => _owner.LiveSettings;

    public bool IsDial => _owner.IsDial;
    public bool IsKey => !_owner.IsDial;

    public IReadOnlyList<LiveSourceOption> Sources => KeyItemViewModel.LiveSourceOptions;

    public LiveSourceOption SelectedSource
    {
        get => KeyItemViewModel.LiveSourceOptions.First(o => o.Kind == Model.Kind);
        set
        {
            Change(() => Model.Kind = value.Kind);
            Touch(nameof(SelectedSource), nameof(ShowsUrl), nameof(ShowsPath), nameof(ShowsCity), nameof(ShowsEntity), nameof(ShowsChannel), nameof(ShowsObs), nameof(ShowsComputer), nameof(ShowsDrive), nameof(ShortestRefresh), nameof(RefreshSeconds), nameof(ShowsCommand), nameof(ShowsToken), nameof(NeedsApproval),
                nameof(WarnAtText), nameof(AlertAtText), nameof(MaximumText), nameof(WorseWhenHigher), nameof(WorseWhenLower));
        }
    }

    public IReadOnlyList<ObsStatOption> ObsStats => Enum.GetValues<ObsStat>()
        .Select(s => new ObsStatOption(s, MasterHub.Core.Localization.LocalizationService.Instance.GetString($"Live_Obs{s}", s.ToString()))).ToList();

    public ObsStatOption SelectedObsStat
    {
        get => ObsStats.First(o => o.Stat == Model.ObsStat);
        set
        {
            Change(() => Model.ObsStat = value.Stat);
            Touch(nameof(SelectedObsStat), nameof(WarnAtText), nameof(AlertAtText), nameof(MaximumText), nameof(WorseWhenHigher), nameof(WorseWhenLower));
        }
    }

    public IReadOnlyList<PcStatOption> PcStats => Enum.GetValues<PcStat>()
        .Select(s => new PcStatOption(s, MasterHub.Core.Localization.LocalizationService.Instance.GetString($"Live_Pc{s}", s.ToString()))).ToList();

    public PcStatOption SelectedPcStat
    {
        get => PcStats.First(o => o.Stat == Model.PcStat);
        set
        {
            Change(() => Model.PcStat = value.Stat);
            Touch(nameof(SelectedPcStat), nameof(ShowsDrive), nameof(ShortestRefresh), nameof(RefreshSeconds), nameof(WarnAtText), nameof(AlertAtText), nameof(MaximumText), nameof(WorseWhenHigher), nameof(WorseWhenLower));
        }
    }

    public bool ShowsComputer => Model.Kind == LiveValueSourceKind.Computer;
    public bool ShowsDrive => ShowsComputer && PcStatReader.TakesDrive(Model.PcStat);
    public string Drive { get => Model.Drive; set { Model.Drive = value ?? ""; Touch(nameof(Drive)); } }
    public int ShortestRefresh => LiveValueSettings.ShortestRefreshOf(Model.Kind, Model.PcStat);

    /// <summary>Changes what is shown; the limits, the end of the ring and the refresh time that come with a value go with it, those the user set stay.</summary>
    private void Change(Action change)
    {
        bool given = Model is { WarnAt: null, AlertAt: null, Maximum: null } || (Model.WarnAt, Model.AlertAt, Model.Maximum, Model.Worse) == Suggested();
        bool givenRefresh = Model.RefreshSeconds == LiveValueSettings.DefaultRefreshOf(Model.Kind, Model.PcStat);
        change();
        Model.RefreshSeconds = givenRefresh ? LiveValueSettings.DefaultRefreshOf(Model.Kind, Model.PcStat) : Math.Max(ShortestRefresh, Model.RefreshSeconds);
        if (given) (Model.WarnAt, Model.AlertAt, Model.Maximum, Model.Worse) = Suggested();
    }

    private (double? Warn, double? Alert, double? Maximum, WorseWhen Worse) Suggested() => Model switch
    {
        { Kind: LiveValueSourceKind.MouseBattery } => (20, 10, 100, WorseWhen.Lower),
        { Kind: LiveValueSourceKind.Obs, ObsStat: ObsStat.DroppedFrames } => (1, 5, null, WorseWhen.Higher),
        { Kind: LiveValueSourceKind.Obs, ObsStat: ObsStat.FreeSpace } => (20, 5, null, WorseWhen.Lower),
        { Kind: LiveValueSourceKind.Computer, PcStat: PcStat.CpuLoad or PcStat.GpuLoad } => (null, null, 100, WorseWhen.Higher),
        { Kind: LiveValueSourceKind.Computer, PcStat: PcStat.CpuTemperature or PcStat.GpuTemperature } => (80, 90, 100, WorseWhen.Higher),
        { Kind: LiveValueSourceKind.Computer, PcStat: PcStat.MemoryLoad or PcStat.DriveUsed } => (85, 95, 100, WorseWhen.Higher),
        { Kind: LiveValueSourceKind.Computer, PcStat: PcStat.DriveFree } => (20, 5, null, WorseWhen.Lower),
        _ => (null, null, null, WorseWhen.Higher)
    };

    public bool ShowsObs => Model.Kind == LiveValueSourceKind.Obs;
    public bool ShowsUrl => Model.Kind is LiveValueSourceKind.WebAddress or LiveValueSourceKind.CalendarNext;
    public bool ShowsPath => Model.Kind == LiveValueSourceKind.WebAddress;
    public bool ShowsCity => Model.Kind == LiveValueSourceKind.Weather;
    public bool ShowsEntity => Model.Kind == LiveValueSourceKind.HomeAssistant;
    public bool ShowsChannel => Model.Kind is LiveValueSourceKind.TwitchViewers or LiveValueSourceKind.KickViewers or LiveValueSourceKind.YouTubeViewers;
    public bool ShowsCommand => Model.Kind == LiveValueSourceKind.Command;
    public bool ShowsToken => ShowsUrl;

    public string Url { get => Model.Url; set { Model.Url = value ?? ""; Touch(nameof(Url)); } }
    public string JsonPath { get => Model.JsonPath; set { Model.JsonPath = value ?? ""; Touch(nameof(JsonPath)); } }
    public string City { get => Model.City; set { Model.City = value ?? ""; Touch(nameof(City)); } }
    public string EntityId { get => Model.EntityId; set { Model.EntityId = value ?? ""; Touch(nameof(EntityId)); } }
    public string Channel { get => Model.Channel; set { Model.Channel = value ?? ""; Touch(nameof(Channel)); } }
    public string Command { get => Model.Command; set { Model.Command = value ?? ""; Touch(nameof(Command), nameof(NeedsApproval)); } }
    public int RefreshSeconds { get => Model.RefreshSeconds; set { Model.RefreshSeconds = Math.Max(ShortestRefresh, value); Touch(nameof(RefreshSeconds)); } }
    public string Before { get => Model.Before; set { Model.Before = value ?? ""; Touch(nameof(Before)); } }
    public string After { get => Model.After; set { Model.After = value ?? ""; Touch(nameof(After)); } }
    public int Decimals { get => Model.Decimals; set { Model.Decimals = Math.Clamp(value, -1, 10); Touch(nameof(Decimals)); } }
    public string Caption { get => Model.Caption; set { Model.Caption = value ?? ""; Touch(nameof(Caption)); } }
    public string PressOpens { get => Model.PressOpens; set { Model.PressOpens = value?.Trim() ?? ""; Touch(nameof(PressOpens)); } }

    public string WarnAtText { get => Show(Model.WarnAt); set { Model.WarnAt = Parse(value); Touch(nameof(WarnAtText)); } }
    public string AlertAtText { get => Show(Model.AlertAt); set { Model.AlertAt = Parse(value); Touch(nameof(AlertAtText)); } }
    public string MaximumText { get => Show(Model.Maximum); set { Model.Maximum = Parse(value); Touch(nameof(MaximumText)); } }

    public bool WorseWhenHigher
    {
        get => Model.Worse == WorseWhen.Higher;
        set { Model.Worse = value ? WorseWhen.Higher : WorseWhen.Lower; Touch(nameof(WorseWhenHigher), nameof(WorseWhenLower)); }
    }

    public bool WorseWhenLower => !WorseWhenHigher;

    /// <summary>A Bearer token typed here goes to the DPAPI token store; the profile keeps only its name. Always empty on load.</summary>
    [ObservableProperty]
    private string _tokenInput = "";

    public bool HasToken => !string.IsNullOrWhiteSpace(Model.TokenName);

    /// <summary>A command key that has not been approved yet (it will not run until the user allows exactly this line).</summary>
    public bool NeedsApproval => Model.Kind == LiveValueSourceKind.Command && Model.IsConfigured && !(Service<ILiveValueService>()?.IsCommandApproved(Model.Command) ?? false);

    partial void OnTokenInputChanged(string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        StoreToken(value);
        Touch(nameof(HasToken));
    }

    [RelayCommand]
    private void ClearToken()
    {
        StoreToken("");
        TokenInput = "";
        Touch(nameof(HasToken));
    }

    [RelayCommand]
    private void ApproveCommand()
    {
        Service<ILiveValueService>()?.ApproveCommand(Model.Command);
        Touch(nameof(NeedsApproval));
    }

    private void StoreToken(string token)
    {
        if (Service<LiveTokenStore>() is not { } store) return;

        if (string.IsNullOrEmpty(token))
        {
            if (!string.IsNullOrEmpty(Model.TokenName)) store.Set(Model.TokenName, "");
            Model.TokenName = "";
            return;
        }
        if (string.IsNullOrEmpty(Model.TokenName)) Model.TokenName = "live-" + Guid.NewGuid().ToString("N")[..12];
        store.Set(Model.TokenName, token);
    }

    private static T? Service<T>() where T : class
    {
        try { return App.Services?.GetService(typeof(T)) as T; }
        catch (ObjectDisposedException) { return null; }
    }

    private void Touch(params string[] names)
    {
        foreach (string n in names) OnPropertyChanged(n);
        _owner.OnLiveSettingsChanged();
    }

    private static string Show(double? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";

    private static double? Parse(string? text) => LiveValueFormatter.TryNumber(text);
}

/// <summary>Live value (T-11): a key that shows a value from a web address, the weather, the next calendar event, Home Assistant or a command.</summary>
public partial class KeyItemViewModel : ILiveValueOwner
{
    bool ILiveValueOwner.IsDial => false;

    void ILiveValueOwner.OnLiveSettingsChanged()
    {
        OnPropertyChanged(nameof(LiveSettings));
        ActionChangedCallback?.Invoke(this);
    }

    private LiveValueEditor? _liveEditor;

    /// <summary>The key's live-value settings (always present; only saved for a <see cref="DeckActionType.LiveValue"/> key).</summary>
    public LiveValueSettings LiveSettings { get; private set; } = new();

    public LiveValueEditor LiveEditor => _liveEditor ??= new LiveValueEditor(this);

    public bool IsLiveValueAction => AssignedAction == DeckActionType.LiveValue;

    /// <summary>How serious the shown value is (not saved): colours the key.</summary>
    public LiveSeverity LiveSeverity { get; set; }

    /// <summary>The next calendar event is about to start (not saved): the key blinks orange.</summary>
    public bool LiveBlink { get; set; }

    /// <summary>The "on" half of the blink (not saved); flipped about once a second by the canvas while <see cref="LiveBlink"/> holds.</summary>
    public bool LiveBlinkOn { get; set; }

    /// <summary>The background the key is drawn with: the severity colour while a warning/alert holds, orange on the "on" half of a blink, otherwise the chosen one.</summary>
    public string RenderBackgroundHex => LiveSeverity switch
    {
        LiveSeverity.Alert => "#B3261E",
        LiveSeverity.Warning => "#B45309",
        _ when LiveBlink && LiveBlinkOn => "#B45309",
        _ => AppStatusBackground ?? TimerBackground ?? AppliedLook.Background ?? NotEmpty(CurrentStateStep?.BackgroundColorHex) ?? BackgroundColorHex
    };

    public static IReadOnlyList<LiveSourceOption> LiveSourceOptions => new LiveSourceOption[]
    {
        new(LiveValueSourceKind.None, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceNone", "— choose a source —")),
        new(LiveValueSourceKind.WebAddress, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceWeb", "Web address (text / JSON)")),
        new(LiveValueSourceKind.Weather, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceWeather", "Weather")),
        new(LiveValueSourceKind.CalendarNext, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceCalendar", "Next calendar event")),
        new(LiveValueSourceKind.HomeAssistant, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceHa", "Home Assistant entity")),
        new(LiveValueSourceKind.Command, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceCommand", "Command (first output line)")),
        new(LiveValueSourceKind.MouseBattery, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceMouse", "Battery of a Razer mouse")),
        new(LiveValueSourceKind.TwitchViewers, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceTwitch", "Viewers on Twitch")),
        new(LiveValueSourceKind.KickViewers, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceKick", "Viewers on Kick")),
        new(LiveValueSourceKind.YouTubeViewers, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceYouTube", "Viewers on YouTube")),
        new(LiveValueSourceKind.Obs, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceObs", "OBS (stream and recording)")),
        new(LiveValueSourceKind.Computer, MasterHub.Core.Localization.LocalizationService.Instance.GetString("Live_SourceComputer", "This computer"))
    };

    public void LoadLiveValue(LiveValueSettings? model)
    {
        LiveSettings = model ?? new LiveValueSettings();
        _liveEditor = null;
        OnPropertyChanged(nameof(LiveSettings));
        OnPropertyChanged(nameof(LiveEditor));
    }

    /// <summary>The settings to save, or <c>null</c> for a key that is not a live-value key.</summary>
    public LiveValueSettings? ToLiveModel() => IsLiveValueAction ? LiveSettings : null;

    private void ResetLiveValue()
    {
        LiveSettings = new LiveValueSettings();
        _liveEditor = null;
        LiveSeverity = LiveSeverity.Normal;
        LiveBlink = false;
        LiveBlinkOn = false;
    }
}
