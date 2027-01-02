using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Models;
using MasterHub.Core.Native;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.Core.Devices;

public partial class MasterHubManager : IMasterHubManager
{
    public static MasterHubManager? ActiveInstance { get; private set; }

    private readonly LedCommandScheduler _leds;

    public MasterHubManager()
    {
        ActiveInstance = this;
        _leds = new LedCommandScheduler(SendLed);
    }

    private MasterHubDeviceHandle? _hBase;
    private MasterHubDeviceHandle? _hKeypad;
    private MasterHubDeviceHandle? _hSlider;
    private MasterHubDeviceHandle? _hRoller;
    private MasterHubDeviceHandle? _hKnob;
    private MasterHubDeviceHandle? _hDial;

    public bool IsKeypadConnected => _hKeypad != null && _hKeypad.IsValid;
    public bool IsSliderConnected => _hSlider != null && _hSlider.IsValid;
    public bool IsRollerConnected => _hRoller != null && _hRoller.IsValid;
    public bool IsBaseConnected => _hBase != null && _hBase.IsValid;
    public bool IsKnobConnected => _hKnob != null && _hKnob.IsValid;
    public bool IsDialConnected => _hDial != null && _hDial.IsValid;

    private volatile bool _isStandby = false;
    public bool IsStandby => _isStandby;

    private readonly bool[] _keyStates = new bool[15];
    private readonly bool[] _rawPhysicalKeyStates = new bool[15];
    private readonly byte[] _sliderValues = new byte[5];
    private readonly byte[] _lastSliderValues = new byte[5];
    private readonly bool[] _knobPressedStates = new bool[3];
    private bool _dialPressed = false;

    // Przyspieszenie dynamiczne obrotu (Velocity Acceleration)
    private readonly long[] _lastKnobTicks = new long[3];
    private readonly long[] _lastRollerTicks = new long[2];
    private long _lastDialTicks = 0;

    private static int CalculateAccelFactor(ref long lastTicks)
    {
        long now = Stopwatch.GetTimestamp();
        long last = lastTicks;
        lastTicks = now;
        if (last == 0) return 1;

        long elapsedMs = (now - last) * 1000 / Stopwatch.Frequency;
        if (elapsedMs < 50) return 3;
        if (elapsedMs < 110) return 2;
        return 1;
    }

    internal static byte FilterFaderValue(byte raw, byte last)
    {
        byte v = raw switch
        {
            <= 2 => 0,
            >= 98 => 100,
            _ => raw
        };

        if (last == v) return last;
        if (Math.Abs((int)last - (int)v) < 2 && v != 0 && v != 100) return last;
        return v;
    }

    private DeckOrientation _hardwareBaseOrientation = DeckOrientation.Horizontal;
    private DeckRotationAngle _effectiveRotationAngle = DeckRotationAngle.Deg0;
    private DeckRotationMode _rotationMode = DeckRotationMode.Auto;
    private int _manualRotationAngle = 0;

    private Thread? _pollThread;
    private readonly CancellationTokenSource _cts = new();
    private CancellationTokenSource? _hotPlugCts;
    private bool _disposed = false;

    // Events
    public event Action<int, bool>? KeyStateChanged; // (keyIndex 0..14, isPressed)
    public event Action<int, byte, int>? SliderValueChanged; // (sliderIndex 0..4, raw 0..255, percent 0..100)
    public event Action<int, int>? RollerRotated; // (rollerIndex 0=Left, 1=Right; direction +1=Up, -1=Down)
    public event Action<int, int>? KnobRotated; // (knobIndex 0..2, delta +1=CW, -1=CCW)
    public event Action<int, bool>? KnobPressed; // (knobIndex 0..2, isPressed)
    public event Action<int>? DialRotated; // (delta +1=CW, -1=CCW)
    public event Action<bool>? DialPressed; // (isPressed)
    public event Action<DeckOrientation>? BaseOrientationChanged;
    public event Action<DeckRotationAngle>? EffectiveRotationChanged;
    public event Action<string>? LogMessage;
    public event Action<List<DeviceInfo>>? DevicesDiscovered;
    public event Action<bool>? StandbyStateChanged;

    /// <summary>A Key Deck / Dial accepted software mode but never answered (argument = module display name).</summary>
    public event Action<string>? ModuleUnresponsive;

    public List<DeviceInfo> ConnectedDevices { get; } = new();
    public IReadOnlyList<bool> CurrentKeyStates => _keyStates;
    public IReadOnlyList<byte> CurrentSliderValues => _sliderValues;
    public Func<int, bool, byte[]>? CustomKeyImageProvider { get; set; }

    public DeckOrientation HardwareBaseOrientation => _hardwareBaseOrientation;
    public DeckRotationAngle EffectiveRotationAngle => _effectiveRotationAngle;

    public DeckRotationMode RotationMode
    {
        get => _rotationMode;
        set
        {
            if (_rotationMode != value)
            {
                _rotationMode = value;
                RecalculateEffectiveRotation();
            }
        }
    }

    public int ManualRotationAngle
    {
        get => _manualRotationAngle;
        set
        {
            if (_manualRotationAngle != value)
            {
                _manualRotationAngle = value;
                RecalculateEffectiveRotation();
            }
        }
    }

    public void SetHardwareOrientation(DeckOrientation newOrientation)
    {
        if (_hardwareBaseOrientation != newOrientation)
        {
            _hardwareBaseOrientation = newOrientation;
            Log($"[Orientation] The base was turned: {newOrientation}");
            BaseOrientationChanged?.Invoke(newOrientation);

            if (_rotationMode == DeckRotationMode.Auto)
            {
                RecalculateEffectiveRotation();
            }
        }
    }

    private void RecalculateEffectiveRotation()
    {
        DeckRotationAngle newAngle = _rotationMode switch
        {
            DeckRotationMode.Manual0 => DeckRotationAngle.Deg0,
            DeckRotationMode.Manual90 => DeckRotationAngle.Deg90,
            DeckRotationMode.Manual180 => DeckRotationAngle.Deg180,
            DeckRotationMode.Manual270 => DeckRotationAngle.Deg270,
            DeckRotationMode.Auto => (_hardwareBaseOrientation == DeckOrientation.Vertical ? DeckRotationAngle.Deg90 : DeckRotationAngle.Deg0),
            _ => DeckRotationAngle.Deg0
        };

        if (_effectiveRotationAngle != newAngle)
        {
            ReleaseHeldKeys(forgetPhysical: false);   // a held key is another key of the turned deck: its release would go to the wrong one
            _effectiveRotationAngle = newAngle;
            _keyImages.Clear();
            Log($"[Orientation] Rotation in use: {(int)newAngle}°");
            EffectiveRotationChanged?.Invoke(newAngle);   // the app sends the pictures of the turned keys
        }
    }

    public void Start()
    {
        Log("Starting MasterHub (own open-source USB HID driver)...");

        try
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        CheckOfficialSoftwareRunning();
        DiscoverAndConnect();

        StartPolling();

        _hotPlugCts = new CancellationTokenSource();
        Task.Run(() => HotPlugBackgroundLoop(_hotPlugCts.Token));
    }

    internal void StartPolling()
    {
        _pollThread = new Thread(PollLoop)
        {
            IsBackground = true,
            Name = "MasterHub-PollThread",
            Priority = ThreadPriority.AboveNormal
        };
        _pollThread.Start();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => OnPowerModeChanged(e.Mode);

    internal void OnPowerModeChanged(PowerModes mode)
    {
        if (mode == PowerModes.Suspend)
        {
            Log("Windows is going to sleep -> modules to standby");
            _sessionEnding = false;   // the message that it woke up brings the deck back now
            LetGoOfTheModules();
        }
        else if (mode == PowerModes.Resume)
        {
            Log("Windows woke up -> waiting for the USB controller...");
            LeaveModulesAlone(TimeSpan.FromSeconds(5));
            Task.Run(async () =>
            {
                await Task.Delay(1500);
                Log("Reconnecting the modules after the wake-up...");
                DiscoverAndConnect();
            });
        }
    }

    /// <summary>Windows is locked: whatever reconnects the deck meanwhile (a resume, a hot-plug) must leave it asleep.</summary>
    private volatile bool _sessionLocked;

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => OnSessionSwitch(e.Reason);

    internal void OnSessionSwitch(SessionSwitchReason reason)
    {
        if (reason == SessionSwitchReason.SessionLock)
        {
            Log("Windows was locked -> modules to standby");
            _sessionLocked = true;
            EnterStandby();
        }
        else if (reason == SessionSwitchReason.SessionUnlock)
        {
            Log("Windows was unlocked -> waking the modules");
            WakeUp();
        }
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e) => OnSessionEnding();

    internal void OnSessionEnding()
    {
        Log("Windows is signing out or shutting down -> turning the modules off");
        LetGoOfTheModules();
        _sessionEnding = true;
    }

    /// <summary>Windows said it is ending. If the app is still here when the time to leave the modules alone is over, the shutdown was called off.</summary>
    private volatile bool _sessionEnding;

    private long _leaveModulesUntil;

    /// <summary>
    /// Until then the search for modules takes nothing. It has an end, because a shutdown can be called off and the message that Windows woke
    /// up can be missing.
    /// </summary>
    internal void LeaveModulesAlone(TimeSpan time) => Volatile.Write(ref _leaveModulesUntil, Environment.TickCount64 + (long)time.TotalMilliseconds);

    /// <summary>The modules are given away or being given away: the search must not take them back.</summary>
    private bool MustLeaveModules => _paused || _disposed || Environment.TickCount64 < Volatile.Read(ref _leaveModulesUntil);

    /// <summary>
    /// Windows falls asleep or shuts down. The search runs every two seconds, also in the moment Windows leaves the apps before that: it must not
    /// put the modules that were just handed back into software mode again.
    /// </summary>
    private void LetGoOfTheModules()
    {
        LeaveModulesAlone(TimeSpan.FromMinutes(1));
        EnterStandby();
        lock (_syncLock) DisconnectAll();   // a module that is being taken over right now is handed back as well
    }

    private void CheckOfficialSoftwareRunning()
    {
        if (MasterHub.Core.SystemControl.ProcessHelper.IsProcessRunning("MasterHUB"))
        {
            Log("⚠️ WARNING: the official Cooler Master MasterHUB.exe is running!");
            Log("   It can block the exclusive USB access to the modules.");
            Log("   Use the red button at the top of the window to close it.");
        }
    }

    private void Log(string message)
    {
        LogMessage?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
    }

    public void DiscoverAndConnect()
    {
        lock (_syncLock) TakeAllModules();   // never together with the search: both would open the same module
    }

    private void TakeAllModules()
    {
        if (_paused || _disposed) return;   // the deck was given away: a resume from sleep must not take it back
        LeaveModulesAlone(TimeSpan.Zero);
        _sessionEnding = false;

        // Bezpieczne rozłączenie poprzednich sesji
        DisconnectAll();

        bool asleep = _sessionLocked;   // after a resume Windows is usually still locked: connect, but stay dark and deaf
        ReleaseHeldControls();
        _isStandby = asleep;
        _leds.Invalidate(); // the modules have just been (re)initialised: resend LED state in full
        _dialImage.Clear();
        _keyImages.Clear(); // ... and the key pictures
        _silent.Clear();    // a fresh start: every module is asked again
        if (!asleep) StandbyStateChanged?.Invoke(false);
        ConnectedDevices.Clear();
        var discovered = ScanUsbDevices();

        // 1. Zawsze najpierw podłączamy Stację Bazową (Base Station) - zasila dok i moduły!
        var baseDev = discovered.FirstOrDefault(d => d.ModuleType == MasterHubModuleType.BaseStation);
        if (baseDev != null)
        {
            ConnectBase(baseDev);
        }

        // 2. Podłączamy Keypad, Slider oraz Rolki
        foreach (var dev in discovered)
        {
            if (dev.ModuleType == MasterHubModuleType.BaseStation) continue;

            switch (dev.ModuleType)
            {
                case MasterHubModuleType.KeyDeck15:
                    ConnectKeypad(dev);
                    break;
                case MasterHubModuleType.Fader5:
                    ConnectSlider(dev);
                    break;
                case MasterHubModuleType.RollerDial:
                    ConnectRoller(dev);
                    break;
                case MasterHubModuleType.Knob3:
                    ConnectKnob(dev);
                    break;
                case MasterHubModuleType.DialDisplay:
                    ConnectDial(dev);
                    break;
                default:
                    Log($"Module found: {dev.Name} [SN: {dev.SerialNumber}]");
                    dev.IsConnected = true;
                    AddOrUpdateConnectedDevice(dev);
                    break;
            }
        }

        DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
        if (_sessionLocked) EnterStandby();
        else WakeModules();
    }

    internal virtual List<DeviceInfo> ScanUsbDevices()
    {
        var list = MasterHubUsbTransport.ScanDevices();

        // Sprawdź również ewentualny monitor IPS (nie-HID)
        if (!list.Any(d => d.ModuleType == MasterHubModuleType.ScreenDisplay))
        {
            list.AddRange(FindScreens(UsbInstances.Present()).Where(screen => !list.Any(d => d.SerialNumber == screen.SerialNumber)));
        }

        return list;
    }

    /// <summary>The screen modules among the USB devices: they are no HID devices, so the search above does not see them.</summary>
    internal static IEnumerable<DeviceInfo> FindScreens(IEnumerable<string> usbDevices)
    {
        foreach (string id in usbDevices)
        {
            var match = Regex.Match(id, @"^USB\\VID_2516&PID_(131E|1312)\\([^\\]+)$", RegexOptions.IgnoreCase);
            if (!match.Success) continue;
            yield return new DeviceInfo
            {
                VendorId = 0x2516,
                ProductId = Convert.ToUInt16(match.Groups[1].Value, 16),
                SerialNumber = match.Groups[2].Value,
                Name = "MasterHub Display (IPS screen)",
                ModuleType = MasterHubModuleType.ScreenDisplay
            };
        }
    }

    /// <summary>Opens one module. Tests give a module made of a pipe, so that connecting runs without a deck.</summary>
    internal virtual MasterHubDeviceHandle? OpenModule(DeviceInfo dev) =>
        MasterHubUsbTransport.ConnectDevice(dev.VendorId, dev.ProductId, dev.SerialNumber);

    /// <summary>The pauses the modules need while they are being taken over.</summary>
    internal virtual void Wait(int milliseconds) => Thread.Sleep(milliseconds);

    private void AddOrUpdateConnectedDevice(DeviceInfo dev)
    {
        var existing = ConnectedDevices.FirstOrDefault(d => d.SerialNumber == dev.SerialNumber || d.ModuleType == dev.ModuleType);
        if (existing != null)
        {
            existing.IsConnected = dev.IsConnected;
            existing.Name = dev.Name;
            existing.SerialNumber = dev.SerialNumber;
            existing.ProductId = dev.ProductId;
            existing.VendorId = dev.VendorId;
        }
        else
        {
            ConnectedDevices.Add(dev);
        }
    }

    private void ConnectBase(DeviceInfo dev)
    {
        Log($"Connecting to the base ({dev.SerialNumber})...");
        _hBase = OpenModule(dev);
        if (_hBase != null && _hBase.IsValid)
        {
            dev.IsConnected = true;
            AddOrUpdateConnectedDevice(dev);
            Log($"Connected to the base. (HID: {_hBase.DevicePath})");

            // Odczytaj początkową orientację akcelerometru stacji bazowej
            int rOrient = _hBase.GetBaseOrientation(out var initOrient);
            if (rOrient == 0)
            {
                SetHardwareOrientation(initOrient);
                Log($"Orientation of the base at the start: {initOrient}");
            }
        }
        else
        {
            dev.IsConnected = false;
            AddOrUpdateConnectedDevice(dev);
            Log($"Could not connect to the base.");
        }
    }

    private void ConnectKeypad(DeviceInfo dev)
    {
        Log($"Connecting to the 15 keys ({dev.SerialNumber})...");
        _hKeypad = OpenPictureModule(dev);
        _dialImage.Clear();
        _keyImages.Clear();
        if (_hKeypad != null && _hKeypad.IsValid)
        {
            dev.IsConnected = true;
            AddOrUpdateConnectedDevice(dev);
            Log($"Connected to the 15 keys. (HID: {_hKeypad.DevicePath})");

            // 1. Aktywacja trybu programowego (Software Mode) – handshake: 2× wysłanie, przerwa 600/200 ms, do 3 prób
            if (!EnterSoftwareModeOrGiveUp(ref _hKeypad, dev, "15-Keypad", isDial: false))
            {
                return;
            }

            // 2. Czarny ekran, zanim zaświeci podświetlenie; obrazy klawiszy wysyła aplikacja, gdy dowie się o module
            BlackKeypad();

            // 3. Wybudzenie podświetlenia ekraników LCD (w uśpieniu tylko bezpieczne minimum)
            byte backlight = _isStandby ? MinBacklight : AtLeastMinimum(_keypadBrightness ?? _currentBrightness);
            int rBl = _hKeypad!.AdjustBacklight(backlight);
            Log($"LCD backlight set to {backlight}% (result: {rBl}).");
        }
        else
        {
            dev.IsConnected = false;
            AddOrUpdateConnectedDevice(dev);
            Log($"Could not connect to the 15 keys.");
            if (MasterHub.Core.SystemControl.ProcessHelper.IsProcessRunning("MasterHUB"))
            {
                Log("   -> Probable cause: the official MasterHUB app blocks the access.");
            }
        }
    }

    private void ConnectSlider(DeviceInfo dev)
    {
        Log($"Connecting to the 5 faders ({dev.SerialNumber})...");
        _hSlider = OpenModule(dev);
        if (_hSlider != null && _hSlider.IsValid)
        {
            dev.IsConnected = true;
            AddOrUpdateConnectedDevice(dev);
            Log($"Connected to the 5 faders. (HID: {_hSlider.DevicePath})");

            // Włącz podświetlenie suwaka w trybie Static (1)
            _hSlider.AdjustLedMode(1, 0xFF, 1, false);
            _hSlider.AdjustLedBrightness(1, 0xFF, ConnectBrightness);

            // Pobierz początkowe wartości
            int rGet = _hSlider.GetSliderValues(_sliderValues);
            for (int i = 0; i < 5; i++)
            {
                _sliderValues[i] = FilterFaderValue(_sliderValues[i], 0);
                _lastSliderValues[i] = _sliderValues[i];
                int pct = Math.Clamp((int)_sliderValues[i], 0, 100);
                SliderValueChanged?.Invoke(i, _sliderValues[i], pct);
            }
            Log($"Fader values at the start: [{string.Join(", ", _sliderValues)}]");
        }
        else
        {
            dev.IsConnected = false;
            AddOrUpdateConnectedDevice(dev);
            Log($"Could not connect to the 5 faders.");
        }
    }

    private void ConnectRoller(DeviceInfo dev)
    {
        Log($"Connecting to the 2 rollers ({dev.SerialNumber})...");
        _hRoller = OpenModule(dev);
        if (_hRoller != null && _hRoller.IsValid)
        {
            dev.IsConnected = true;
            AddOrUpdateConnectedDevice(dev);
            Log($"Connected to the 2 rollers. (HID: {_hRoller.DevicePath})");

            // Włącz podświetlenie rolek (jeśli obecne)
            _hRoller.AdjustLedBrightness(2, 0xFF, ConnectBrightness);
        }
        else
        {
            dev.IsConnected = false;
            AddOrUpdateConnectedDevice(dev);
            Log($"Could not connect to the 2 rollers.");
        }
    }

    private void ConnectKnob(DeviceInfo dev)
    {
        Log($"Connecting to the 3 knobs ({dev.SerialNumber})...");
        _hKnob = OpenModule(dev);
        if (_hKnob != null && _hKnob.IsValid)
        {
            dev.IsConnected = true;
            AddOrUpdateConnectedDevice(dev);
            Log($"Connected to the 3 knobs. (HID: {_hKnob.DevicePath})");

            _hKnob.SetKnobLedMode(0xFF, 1, false);
            _hKnob.SetKnobLedBrightness(0xFF, ConnectBrightness);
        }
        else
        {
            dev.IsConnected = false;
            AddOrUpdateConnectedDevice(dev);
            Log("Could not connect to the 3 knobs.");
        }
    }

    private void ConnectDial(DeviceInfo dev)
    {
        Log($"Connecting to the dial ({dev.SerialNumber})...");
        _dialImage.Clear();
        _hDial = OpenPictureModule(dev);
        if (_hDial != null && _hDial.IsValid)
        {
            dev.IsConnected = true;
            AddOrUpdateConnectedDevice(dev);
            Log($"Connected to the dial. (HID: {_hDial.DevicePath})");

            // KRYTYCZNE: Natychmiastowe włączenie Software Mode, aby zapobiec zawieszeniu MCU!
            if (!EnterSoftwareModeOrGiveUp(ref _hDial, dev, "Dial IPS", isDial: true))
            {
                return;
            }

            byte backlight = _isStandby ? MinBacklight : AtLeastMinimum(_dialBrightness ?? _currentBrightness);
            int rBl = _hDial!.AdjustDialBacklight(backlight);
            Log($"Dial backlight set to {backlight}% (result: {rBl}).");
        }
        else
        {
            dev.IsConnected = false;
            AddOrUpdateConnectedDevice(dev);
            Log("Could not connect to the dial.");
        }
    }

    /// <summary>
    /// Runs the software-mode handshake (see <see cref="SoftwareModeHandshake"/>) for a Key Deck / Dial handle.
    /// When the module never answers it is released, reported through <see cref="ModuleUnresponsive"/> and dropped.
    /// </summary>
    private bool EnterSoftwareModeOrGiveUp(ref MasterHubDeviceHandle? handle, DeviceInfo dev, string displayName, bool isDial)
    {
        var link = new HandleHandshakeLink(handle!, isDial);
        var sw = Stopwatch.StartNew();
        var result = SoftwareModeHandshake.Run(link, Wait, msg => Log($"[{displayName}] {msg}"));
        if (result.Ready)
        {
            Log($"Software mode is on ({displayName}, attempt {result.Attempts}, {sw.ElapsedMilliseconds} ms).");
            _silent.Remove(dev.SerialNumber);
            return true;
        }

        Log($"⚠️ The module {displayName} does not answer after {result.Attempts} attempts – restart the app, or take the module off and put it back.");
        try { handle!.Release(500); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        handle!.Dispose();
        handle = null;
        dev.IsConnected = false;
        AddOrUpdateConnectedDevice(dev);
        _silent.Add(dev.SerialNumber, displayName);
        ModuleUnresponsive?.Invoke(displayName);
        return false;
    }

    /// <summary>The lowest backlight the screens may get: 0 locks the controller of the keys and of the dial.</summary>
    private const byte MinBacklight = 1;

    private static byte AtLeastMinimum(byte brightness) => Math.Max(MinBacklight, brightness);

    private byte _currentBrightness = 100;
    private byte? _keypadBrightness;   // set apart from the rest of the deck, also while it sleeps: used by the next wake-up
    private byte? _dialBrightness;
    public byte CurrentBrightness => _currentBrightness;

    /// <summary>The lights of a module that is plugged in while the deck sleeps stay off.</summary>
    private byte ConnectBrightness => _isStandby ? (byte)0 : _currentBrightness;

    /// <summary>
    /// Lets go of every key, knob and dial that is held: its release will not be read (the deck falls asleep, or the module is gone), and
    /// without one a push-to-talk key would keep the microphone open and the next press of the key would be ignored.
    /// </summary>
    private void ReleaseHeldControls()
    {
        ReleaseHeldKeys(forgetPhysical: true);
        ReleaseHeldKnobs();
        ReleaseHeldDial();
    }

    private void ReleaseHeldKeys(bool forgetPhysical)
    {
        for (int i = 0; i < _keyStates.Length; i++)
        {
            if (forgetPhysical) _rawPhysicalKeyStates[i] = false;
            if (!_keyStates[i]) continue;
            _keyStates[i] = false;
            KeyStateChanged?.Invoke(i, false);
        }
    }

    private void ReleaseHeldKnobs()
    {
        for (int k = 0; k < _knobPressedStates.Length; k++)
        {
            if (!_knobPressedStates[k]) continue;
            _knobPressedStates[k] = false;
            KnobPressed?.Invoke(k, false);
        }
    }

    private void ReleaseHeldDial()
    {
        if (!_dialPressed) return;
        _dialPressed = false;
        DialPressed?.Invoke(false);
    }

    /// <summary>What was pressed or turned while the deck slept is forgotten.</summary>
    private void DiscardPendingInput()
    {
        _hKeypad?.DiscardPendingInput();
        _hSlider?.DiscardPendingInput();
        _hRoller?.DiscardPendingInput();
        _hBase?.DiscardPendingInput();
        _hKnob?.DiscardPendingInput();
        _hDial?.DiscardPendingInput();
    }

    /// <summary>One black fill for the whole keypad. The pictures of the keys are the app's business.</summary>
    private void BlackKeypad()
    {
        lock (_keypadLock)
        {
            _keyImages.Clear();
            try { _hKeypad?.FillScreen(0, 0, 0); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }
    }

    public void EnterStandby()
    {
        _isStandby = true;
        ReleaseHeldControls();
        _holds.Clear();   // standby wins over a module test
        Log($"[PERFORMANCE] Key pictures: sent {_keyImages.Sent}, skipped as unchanged {_keyImages.Skipped}");
        _dialImage.Clear();
        _keyImages.Clear();
        _leds.Clear(); // a late colour must never light a sleeping deck
        StandbyStateChanged?.Invoke(true);
        Log("Modules to standby...");

        // 1. Moduł 15 klawiszy LCD – pod blokadą obrazów, aby wygaszenie nie wpadło w środek wysyłanego obrazu
        if (_hKeypad != null && _hKeypad.IsValid)
        {
            bool locked = _keypadLock.TryEnter(TimeSpan.FromMilliseconds(1000));
            try
            {
                _hKeypad.FillScreen(0, 0, 0);
                _hKeypad.AdjustBacklight(1); // 1 = bezpieczna minimalna jasność (0 zawiesza MCU na USB)
            }
            catch (Exception ex)
            {
                Log($"Standby of the 15 keys failed: {ex.Message}");
            }
            finally
            {
                if (locked) _keypadLock.Exit();
            }
        }

        // 2. Stacja bazowa (Base Plate)
        if (_hBase != null && _hBase.IsValid)
        {
            try
            {
                _hBase.AdjustLedBrightness(0, 0, 0);
                _hBase.AdjustLedBrightness(0, 0xFF, 0);
                _hBase.AdjustLedMode(0, 0, 0, false);
                _hBase.AdjustLedColor(0, 0, 0, 0, 0, false);
                _hBase.AdjustLedColor(0, 0xFF, 0, 0, 0, false);
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        // 3. Moduł suwaków (Sliders)
        if (_hSlider != null && _hSlider.IsValid)
        {
            try
            {
                _hSlider.AdjustLedBrightness(1, 0, 0);
                _hSlider.AdjustLedBrightness(1, 0xFF, 0);
                _hSlider.AdjustLedBrightness(0, 0xFF, 0);
                _hSlider.AdjustLedMode(1, 0xFF, 0, false);
                _hSlider.AdjustLedColor(1, 0xFF, 0, 0, 0, false);
                for (byte s = 0; s < 5; s++)
                {
                    _hSlider.AdjustLedBrightness(1, s, 0);
                    _hSlider.AdjustLedColor(1, s, 0, 0, 0, false);
                }
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        // 4. Moduł rolek (Rollers)
        if (_hRoller != null && _hRoller.IsValid)
        {
            try
            {
                _hRoller.AdjustLedBrightness(2, 0, 0);
                _hRoller.AdjustLedBrightness(2, 0xFF, 0);
                _hRoller.AdjustLedBrightness(0, 0xFF, 0);
                _hRoller.AdjustLedMode(2, 0xFF, 0, false);
                _hRoller.AdjustLedColor(2, 0xFF, 0, 0, 0, false);
                for (byte r = 0; r < 2; r++)
                {
                    _hRoller.AdjustLedBrightness(2, r, 0);
                    _hRoller.AdjustLedColor(2, r, 0, 0, 0, false);
                }
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        // 5. Moduł 3 pokręteł (Knobs)
        if (_hKnob != null && _hKnob.IsValid)
        {
            try
            {
                _hKnob.SetKnobLedBrightness(0xFF, 0);
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        // 6. Moduł Dial IPS
        if (_hDial != null && _hDial.IsValid)
        {
            bool locked = _dialLock.TryEnter(TimeSpan.FromMilliseconds(1000));
            try
            {
                _hDial.FillDialColor(0, 0, 0);
                _hDial.AdjustDialBacklight(1); // 1 = bezpieczna minimalna jasność (0 zawiesza MCU na USB)
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
            finally
            {
                if (locked) _dialLock.Exit();
            }
        }
    }

    public void WakeUp()
    {
        _sessionLocked = false;
        if (_paused) return;   // unlocking Windows does not end a pause
        if (_hKeypad == null && _hSlider == null && _hBase == null && _hRoller == null && _hKnob == null && _hDial == null)
        {
            DiscoverAndConnect();
            return;
        }

        WakeModules();
    }

    private void WakeModules()
    {
        DiscardPendingInput();   // before the poll loop reads again: keys pressed on a locked PC must not run now
        ReleaseHeldControls();
        _isStandby = false;
        _leds.Invalidate(); // the modules have just been (re)initialised: resend LED state in full
        _dialImage.Clear();
        _keyImages.Clear(); // the screen was blanked for the standby
        Log("Waking the modules from standby...");

        // 1. Moduł 15 klawiszy LCD
        if (_hKeypad != null && _hKeypad.IsValid)
        {
            try
            {
                _hKeypad.SetSwMode(true);
                _hKeypad.AdjustBacklight(AtLeastMinimum(_keypadBrightness ?? _currentBrightness));
            }
            catch (Exception ex)
            {
                Log($"Waking the 15 keys failed: {ex.Message}");
            }
        }

        // 2. Stacja bazowa
        if (_hBase != null && _hBase.IsValid)
        {
            try 
            { 
                _hBase.AdjustLedMode(0, 0, 1, false);
                _hBase.AdjustLedBrightness(0, 0, _currentBrightness); 
            } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        // 3. Moduł suwaków
        if (_hSlider != null && _hSlider.IsValid)
        {
            try 
            { 
                _hSlider.AdjustLedMode(1, 0xFF, 1, false);
                _hSlider.AdjustLedBrightness(1, 0xFF, _currentBrightness); 
            } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        // 4. Moduł rolek
        if (_hRoller != null && _hRoller.IsValid)
        {
            try 
            { 
                _hRoller.AdjustLedMode(2, 0xFF, 1, false);
                _hRoller.AdjustLedBrightness(2, 0xFF, _currentBrightness); 
            } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        // 5. Moduł 3 pokręteł
        if (_hKnob != null && _hKnob.IsValid)
        {
            try
            {
                _hKnob.SetKnobLedMode(0xFF, 1, false);
                _hKnob.SetKnobLedBrightness(0xFF, _currentBrightness);
            } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        // 6. Moduł Dial IPS
        if (_hDial != null && _hDial.IsValid)
        {
            try
            {
                _hDial.SetDialSwMode(true);
                _hDial.AdjustDialBacklight(AtLeastMinimum(_dialBrightness ?? _currentBrightness));
            } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        StandbyStateChanged?.Invoke(false);
    }

    // ── LED: every live update goes through the scheduler (coalescing, diffs, ≥ 40 ms per knobs/faders module) ──

    private static byte AllOrIndex(int index, int count) => index >= 0 && index < count ? (byte)index : (byte)0xFF;

    private MasterHubDeviceHandle? HandleFor(LedDevice device) => device switch
    {
        LedDevice.Base => _hBase,
        LedDevice.Faders => _hSlider,
        LedDevice.Rollers => _hRoller,
        LedDevice.Knobs => _hKnob,
        _ => null
    };

    /// <summary>Writes one scheduled LED command to the module (runs on the scheduler's thread).</summary>
    private int SendLed(LedCommand c)
    {
        var handle = HandleFor(c.Device);
        if (_isStandby || handle == null || !handle.IsValid) return 7;

        try
        {
            // device type in the report: base 0, faders 1, rollers and knobs 2 (never the persist byte: flash wear)
            byte type = c.Device switch { LedDevice.Base => (byte)0, LedDevice.Faders => (byte)1, _ => (byte)2 };
            int ret = c.Kind switch
            {
                LedKind.Mode => handle.AdjustLedMode(type, c.Index, c.V1, false),
                LedKind.Color => handle.AdjustLedColor(type, c.Index, c.V1, c.V2, c.V3, false),
                LedKind.Brightness => handle.AdjustLedBrightness(type, c.Index, c.V1),
                LedKind.Speed => handle.AdjustLedSpeed(c.V1),
                _ => -1
            };
            if (ret != 0)
            {
                Log($"[LED {c.Device} #{c.Index}] {c.Kind} was not accepted (code: {ret})");
                HardwareFault?.Invoke(ModuleOf(c.Device), HardwareFaultKind.LightsFailed, $"{c.Kind}, code {ret}");
            }
            return ret;
        }
        catch (Exception ex)
        {
            Log($"[LED ERROR {c.Device}] {ex.Message}");
            return -1;
        }
    }

    /// <summary>LED reports sent / skipped / coalesced so far (for the periodic performance line).</summary>
    public string LedStatistics =>
        $"LED: sent {_leds.SentCount}, unchanged {_leds.SkippedUnchangedCount}, coalesced {_leds.CoalescedCount}, dropped {_leds.DroppedStaleCount}";

    public void SetBacklight(byte brightness)
    {
        _currentBrightness = brightness;
        _keypadBrightness = null;
        _dialBrightness = null;
        if (_isStandby) return;   // the deck sleeps: the wake-up uses it

        lock (_keypadLock)
        {
            try { if (!_isStandby && _hKeypad is { IsValid: true } keypad) keypad.AdjustBacklight(AtLeastMinimum(brightness)); }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        lock (_dialLock)
        {
            try { if (!_isStandby && _hDial is { IsValid: true } dial) dial.AdjustDialBacklight(AtLeastMinimum(brightness)); }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        Led(new LedCommand(LedDevice.Base, 0, LedKind.Brightness, brightness));
        Led(new LedCommand(LedDevice.Faders, 0xFF, LedKind.Brightness, brightness));
        Led(new LedCommand(LedDevice.Rollers, 0xFF, LedKind.Brightness, brightness));
        Led(new LedCommand(LedDevice.Knobs, 0xFF, LedKind.Brightness, brightness));

        Log($"Brightness of the backlight and the LEDs set to: {brightness}%");
    }

    public void SetLedColor(byte r, byte g, byte b)
    {
        SetBaseLedColor(r, g, b);
        SubmitStatic(LedDevice.Faders, 0xFF, r, g, b);
        SubmitStatic(LedDevice.Rollers, 0xFF, r, g, b);
    }

    /// <summary>Static mode first (the colour only shows in static mode), then the colour.</summary>
    private void SubmitStatic(LedDevice device, byte index, byte r, byte g, byte b)
    {
        Led(new LedCommand(device, index, LedKind.Mode, (byte)LedEffect.Static));
        Led(new LedCommand(device, index, LedKind.Color, r, g, b));
    }

    public void SetSliderLedColor(int sliderIndex, byte r, byte g, byte b) =>
        SubmitStatic(LedDevice.Faders, AllOrIndex(sliderIndex, 5), r, g, b);

    public void SetSliderLedBrightness(int sliderIndex, byte brightness) =>
        Led(new LedCommand(LedDevice.Faders, AllOrIndex(sliderIndex, 5), LedKind.Brightness, brightness));

    public void SetBaseLedColor(byte r, byte g, byte b) => SubmitStatic(LedDevice.Base, 0, r, g, b);

    public void SetBaseLedBrightness(byte brightness) =>
        Led(new LedCommand(LedDevice.Base, 0, LedKind.Brightness, brightness));

    public void SetRollerLedColor(int rollerIndex, byte r, byte g, byte b) =>
        SubmitStatic(LedDevice.Rollers, AllOrIndex(rollerIndex, 2), r, g, b);

    public void SetRollerLedBrightness(int rollerIndex, byte brightness) =>
        Led(new LedCommand(LedDevice.Rollers, AllOrIndex(rollerIndex, 2), LedKind.Brightness, brightness));

    public void SetKnobLedColor(int knobIndex, byte r, byte g, byte b) =>
        SubmitStatic(LedDevice.Knobs, AllOrIndex(knobIndex, 3), r, g, b);

    public void SetKnobLedBrightness(int knobIndex, byte brightness) =>
        Led(new LedCommand(LedDevice.Knobs, AllOrIndex(knobIndex, 3), LedKind.Brightness, brightness));

    public void SetKnobLedMode(int knobIndex, KnobLedMode mode) =>
        Led(new LedCommand(LedDevice.Knobs, AllOrIndex(knobIndex, 3), LedKind.Mode, (byte)mode));

    // ── lighting effects of the base and the faders (0x02 0x2C mode, 0x02 0x30 speed) ──────────

    /// <summary>The base's edge light is only addressed as index 0 (index 0xFF is ignored by it).</summary>
    public void SetBaseLedMode(LedEffect effect) =>
        Led(new LedCommand(LedDevice.Base, 0, LedKind.Mode, (byte)effect));

    public void SetSliderLedMode(int sliderIndex, LedEffect effect) =>
        Led(new LedCommand(LedDevice.Faders, AllOrIndex(sliderIndex, 5), LedKind.Mode, (byte)effect));

    /// <summary>Effect speed 0..100 (one setting for the whole M0 family on the shared report).</summary>
    public void SetLedSpeed(byte speed)
    {
        byte clamped = Math.Min(speed, (byte)100);
        Led(new LedCommand(LedDevice.Base, 0, LedKind.Speed, clamped));
    }

    public void SetDialBrightness(byte brightness)
    {
        _dialBrightness = brightness;
        if (_isStandby || _hDial is not { IsValid: true }) return;

        lock (_dialLock)
        {
            try
            {
                if (_isStandby || _hDial is not { IsValid: true } dial) return;
                int ret = dial.AdjustDialBacklight(AtLeastMinimum(brightness));
                Log($"[DIAL BRIGHTNESS] Screen backlight: {brightness}% (code: {ret})");
            }
            catch (Exception ex)
            {
                Log($"[DIAL BRIGHTNESS ERROR] {ex.Message}");
            }
        }
    }

    public void SetDialColor(byte r, byte g, byte b)
    {
        if (_isStandby || _hDial is not { IsValid: true } || _holds.IsHeld(MasterHubModuleType.DialDisplay)) return;

        lock (_dialLock)
        {
            try
            {
                if (_isStandby || _hDial is not { IsValid: true } dial) return;
                _dialImage.Clear();
                int ret = dial.FillDialColor(r, g, b);
                Log($"[DIAL COLOR] Plain color RGB({r}, {g}, {b}) (code: {ret})");
            }
            catch (Exception ex)
            {
                Log($"[DIAL COLOR ERROR] {ex.Message}");
            }
        }
    }

    private readonly System.Threading.Lock _dialLock = new();

    /// <summary>What the dial shows (T-30): an unchanged picture is neither encoded nor sent again.</summary>
    private readonly SentKeyImages _dialImage = new(keys: 1);

    public void SetDialImage(byte[] jpeg)
    {
        if (_disposed || _isStandby || _hDial == null || !_hDial.IsValid || jpeg == null || jpeg.Length == 0) return;
        if (_holds.IsHeld(MasterHubModuleType.DialDisplay)) return;

        lock (_dialLock)
        {
            try
            {
                if (_dialImage.IsAlreadyShown(0, jpeg, 0)) return;

                byte[] finalJpeg = ButtonImageRenderer.RenderDialImage(jpeg, "Cover");
                _dialImage.Forget(0);   // a write that fails halfway leaves the screen in an unknown state
                Interlocked.Increment(ref _dialWrites);
                int result = _hDial.DisplayPictureOnDial(finalJpeg, finalJpeg.Length);
                ReportPictureResult(MasterHubModuleType.DialDisplay, result);
                if (result == 0) _dialImage.Remember(0, jpeg, 0);
            }
            catch (Exception ex)
            {
                Log($"Sending the 240x240 picture to the dial failed: {ex.Message}");
            }
        }
    }

    public Task<bool> SetDialImageAsync(byte[] imageBytes)
    {
        return Task.Run(() =>
        {
            try
            {
                SetDialImage(imageBytes);
                return true;
            }
            catch
            {
                return false;
            }
        });
    }

    public void SetKeypadBrightness(byte brightness)
    {
        _keypadBrightness = brightness;
        if (_isStandby || _hKeypad is not { IsValid: true }) return;

        lock (_keypadLock)
        {
            try
            {
                if (_isStandby || _hKeypad is not { IsValid: true } keypad) return;
                int ret = keypad.AdjustBacklight(AtLeastMinimum(brightness));
                Log($"[KEYPAD LCD] Screen backlight: {brightness}% (code: {ret})");
            }
            catch (Exception ex)
            {
                Log($"[KEYPAD BRIGHTNESS ERROR] {ex.Message}");
            }
        }
    }

    public void InitializeKeypadDisplay()
    {
        if (_disposed || _isStandby || _hKeypad == null || !_hKeypad.IsValid) return;
        BlackKeypad();
    }

    private readonly System.Threading.Lock _keypadLock = new();

    /// <summary>What each key of the keypad shows (T-30): a picture that did not change is not sent again.</summary>
    private readonly SentKeyImages _keyImages = new();

    /// <summary>How many key pictures went to the device and how many were skipped as unchanged (for the performance line and tests).</summary>
    public (long Sent, long Skipped) KeyImageCounts => (_keyImages.Sent, _keyImages.Skipped);

    public void UpdateKeyDisplay(int keyIndex, bool isPressed)
    {
        if (_disposed || _isStandby || _hKeypad == null || !_hKeypad.IsValid || keyIndex < 0 || keyIndex >= 15) return;
        if (_holds.IsHeld(MasterHubModuleType.KeyDeck15)) return;

        lock (_keypadLock)
        {
            try
            {
                byte[] jpeg = CustomKeyImageProvider != null
                    ? CustomKeyImageProvider(keyIndex, isPressed)
                    : (isPressed ? ButtonImageRenderer.GetButtonJpeg(keyIndex + 1, "CLICK", true) : ButtonImageRenderer.GetBlankJpeg());

                int angle = (int)_effectiveRotationAngle;
                int physicalKey = KeyOrientationHelper.LogicalToPhysicalIndex(keyIndex, angle);
                byte[] finalJpeg = (angle != 0) ? ButtonImageRenderer.RotateJpeg(jpeg, angle) : jpeg;

                _keyImages.Forget(keyIndex);   // this picture is not remembered: the next SetKeyImage sends whatever it is
                SendKeyPicture((byte)physicalKey, finalJpeg);
            }
            catch (Exception ex)
            {
                Log($"Redrawing key failed, key #{keyIndex + 1}: {ex.Message}");
            }
        }
    }

    public void SetKeyImage(int keyIndex, byte[] jpeg)
    {
        if (_disposed || _isStandby || _hKeypad == null || !_hKeypad.IsValid || keyIndex < 0 || keyIndex >= 15 || jpeg == null || jpeg.Length == 0) return;
        if (_holds.IsHeld(MasterHubModuleType.KeyDeck15)) return;

        lock (_keypadLock)
        {
            try
            {
                int angle = (int)_effectiveRotationAngle;
                if (_keyImages.IsAlreadyShown(keyIndex, jpeg, angle)) return;   // the key shows exactly this already

                int physicalKey = KeyOrientationHelper.LogicalToPhysicalIndex(keyIndex, angle);
                byte[] finalJpeg = (angle != 0) ? ButtonImageRenderer.RotateJpeg(jpeg, angle) : jpeg;

                _keyImages.Forget(keyIndex);   // a write that fails halfway leaves the key in an unknown state
                if (SendKeyPicture((byte)physicalKey, finalJpeg) == 0) _keyImages.Remember(keyIndex, jpeg, angle);
            }
            catch (Exception ex)
            {
                Log($"Sending the picture failed, key #{keyIndex + 1}: {ex.Message}");
            }
        }
    }

    private int SendKeyPicture(byte physicalKey, byte[] jpeg)
    {
        long started = Stopwatch.GetTimestamp();
        int result = _hKeypad!.DisplayPictureOnButton(physicalKey, jpeg, jpeg.Length);
        Interlocked.Increment(ref _keyWrites);
        Interlocked.Add(ref _keyWriteTicks, Stopwatch.GetTimestamp() - started);
        ReportPictureResult(MasterHubModuleType.KeyDeck15, result);
        return result;
    }

    public void SetPanoramicWallpaper(byte[] jpeg)
    {
        if (_disposed || _isStandby || _hKeypad == null || !_hKeypad.IsValid || jpeg == null || jpeg.Length == 0) return;
        if (_holds.IsHeld(MasterHubModuleType.KeyDeck15)) return;

        lock (_keypadLock)
        {
            try
            {
                byte[] finalJpeg = ButtonImageRenderer.RotatePanoramicJpeg(jpeg, (int)_effectiveRotationAngle);

                _keyImages.Clear();   // the whole panel changes: no key picture is known any more
                int result = _hKeypad.DisplayPanoramicPicture(finalJpeg, finalJpeg.Length);
                ReportPictureResult(MasterHubModuleType.KeyDeck15, result);
                if (result == 0) _keyImages.RememberPanel(finalJpeg);
            }
            catch (Exception ex)
            {
                Log($"Sending the 480x272 picture of the whole panel failed: {ex.Message}");
            }
        }
    }

    public Task<bool> SetPanoramicWallpaperAsync(byte[] imageBytes)
    {
        return Task.Run(() =>
        {
            try
            {
                SetPanoramicWallpaper(imageBytes);
                return true;
            }
            catch
            {
                return false;
            }
        });
    }

    private readonly System.Threading.Lock _syncLock = new();

    public void SyncConnectedDevices()
    {
        lock (_syncLock)
        {
            if (MustLeaveModules) return;
            try
            {
                if (_sessionEnding)
                {
                    Log("Windows did not shut down after all -> taking the modules back");
                    TakeAllModules();   // not only connected: they were put to sleep as well
                    return;
                }

                var currentUsb = ScanUsbDevices();
                bool attached = false;
                bool stateChanged = _silent.KeepOnly(currentUsb.Select(d => d.SerialNumber));   // a stuck module was taken off

                // 1. Sprawdź, czy któreś z aktualnie połączonych urządzeń zostało fizycznie odłączone
                var disconnected = ConnectedDevices.Where(d => d.IsConnected && !currentUsb.Any(u => u.SerialNumber == d.SerialNumber)).ToList();
                foreach (var dev in disconnected)
                {
                    stateChanged = true;
                    dev.IsConnected = false;
                    Log($"[Hot-Plug] Module removed: {dev.Name} (SN: {dev.SerialNumber})");

                    switch (dev.ModuleType)
                    {
                        case MasterHubModuleType.KeyDeck15:
                            _hKeypad?.Dispose();
                            _hKeypad = null;
                            ReleaseHeldKeys(forgetPhysical: true);   // nobody will read the release of a held key any more
                            break;
                        case MasterHubModuleType.Fader5:
                            _hSlider?.Dispose();
                            _hSlider = null;
                            break;
                        case MasterHubModuleType.RollerDial:
                            _hRoller?.Dispose();
                            _hRoller = null;
                            break;
                        case MasterHubModuleType.Knob3:
                            _hKnob?.Dispose();
                            _hKnob = null;
                            ReleaseHeldKnobs();
                            break;
                        case MasterHubModuleType.DialDisplay:
                            try { _hDial?.SetDialSwMode(false); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
                            _hDial?.Dispose();
                            _hDial = null;
                            ReleaseHeldDial();
                            break;
                        case MasterHubModuleType.BaseStation:
                            _hBase?.Dispose();
                            _hBase = null;
                            break;
                    }
                }

                // 2. Sprawdź, czy podłączono nowe moduły (lub ponownie wpięto w stację dokującą)
                var baseDev = currentUsb.FirstOrDefault(d => d.ModuleType == MasterHubModuleType.BaseStation);
                if (baseDev != null && (_hBase == null || !_hBase.IsValid))
                {
                    ConnectBase(baseDev);
                    stateChanged = attached = true;
                }

                foreach (var dev in currentUsb)
                {
                    if (dev.ModuleType == MasterHubModuleType.BaseStation) continue;
                    if (MustLeaveModules) break;   // the app closes or Windows falls asleep meanwhile

                    bool needConnect = dev.ModuleType switch
                    {
                        MasterHubModuleType.KeyDeck15 => _hKeypad == null || !_hKeypad.IsValid,
                        MasterHubModuleType.Fader5 => _hSlider == null || !_hSlider.IsValid,
                        MasterHubModuleType.RollerDial => _hRoller == null || !_hRoller.IsValid,
                        MasterHubModuleType.Knob3 => _hKnob == null || !_hKnob.IsValid,
                        MasterHubModuleType.DialDisplay => _hDial == null || !_hDial.IsValid,
                        _ => false
                    };

                    if (needConnect && _silent.MayTry(dev.SerialNumber))
                    {
                        stateChanged = attached = true;
                        Log($"[Hot-Plug] Module attached: {dev.Name} (SN: {dev.SerialNumber})");
                        switch (dev.ModuleType)
                        {
                            case MasterHubModuleType.KeyDeck15:
                                ConnectKeypad(dev);
                                break;
                            case MasterHubModuleType.Fader5:
                                ConnectSlider(dev);
                                break;
                            case MasterHubModuleType.RollerDial:
                                ConnectRoller(dev);
                                break;
                            case MasterHubModuleType.Knob3:
                                ConnectKnob(dev);
                                break;
                            case MasterHubModuleType.DialDisplay:
                                ConnectDial(dev);
                                break;
                        }
                    }
                }

                if (attached) _leds.Invalidate();   // a module that was off has lost its colours: the app sends the same ones again, and they must go out
                if (stateChanged)
                {
                    DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
                }
            }
            catch (Exception ex)
            {
                Log($"Hot-plug update failed: {ex.Message}");
            }
        }
    }

    private void PollLoop()
    {
        byte[] ioKey = new byte[256];
        byte[] ioSlider = new byte[256];
        byte[] ioRoller = new byte[256];
        byte[] ioBase = new byte[256];
        byte[] ioKnob = new byte[256];
        byte[] ioDial = new byte[256];
        byte[] sliderPollBuf = new byte[5];
        int loopCount = 0;

        while (!_cts.Token.IsCancellationRequested)
        {
            try
            {
                // 1. Sprawdzanie klawiatury 15 klawiszy
                var hKeypad = _hKeypad;
                if (hKeypad != null && hKeypad.IsValid && !_isStandby)
                {
                    while (true)
                    {
                        int retIo = hKeypad.ReadInputReport(ioKey, 0, out int keyLength);
                        if (retIo == 0)
                        {
                            int keyOffset = -1;
                            if (ioKey[0] == 0x01 && keyLength >= 21) keyOffset = 6;
                            else if (ioKey[0] == 0x00 && keyLength >= 22 && ioKey[1] == 0x01) keyOffset = 7;
                            else if (ioKey[0] == 0x02 && keyLength >= 17) keyOffset = 2;
                            else if (ioKey[0] == 0x00 && keyLength >= 18 && ioKey[1] == 0x02) keyOffset = 3;
                            else if (ioKey[0] == 0x0F && keyLength >= 16) keyOffset = 1;

                            if (keyOffset >= 0)
                            {
                                int angle = (int)_effectiveRotationAngle;
                                for (int i = 0; i < 15; i++)
                                {
                                    bool isDown = ioKey[keyOffset + i] == 1;
                                    if (isDown != _rawPhysicalKeyStates[i])
                                    {
                                        _rawPhysicalKeyStates[i] = isDown;
                                        int logicalKey = KeyOrientationHelper.PhysicalToLogicalIndex(i, angle);
                                        if (logicalKey >= 0 && logicalKey < 15)
                                        {
                                            if (isDown != _keyStates[logicalKey])
                                            {
                                                _keyStates[logicalKey] = isDown;
                                                KeyStateChanged?.Invoke(logicalKey, isDown);
                                                Log($"Key #{logicalKey + 1} (physical #{i + 1}) -> {(isDown ? "DOWN" : "UP")}");
                                                if (CustomKeyImageProvider != null)
                                                {
                                                    int keyIdx = logicalKey;
                                                    bool down = isDown;
                                                    Task.Run(() => UpdateKeyDisplay(keyIdx, down));
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        else if (retIo == 7) // 7 = fizycznie odłączony
                        {
                            Log("[Hot-Plug] The 15 keys were taken off.");
                            hKeypad.Dispose();
                            if (_hKeypad == hKeypad) _hKeypad = null;
                            ReleaseHeldKeys(forgetPhysical: true);
                            var d = ConnectedDevices.FirstOrDefault(x => x.ModuleType == MasterHubModuleType.KeyDeck15);
                            if (d != null) d.IsConnected = false;
                            DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
                            Task.Run(SyncConnectedDevices);
                            break;
                        }
                        else
                        {
                            break;
                        }
                    }
                }

                // 2. Obsługa suwaków: natychmiastowe zdarzenia interrupt (120 Hz) + okresowy fallback Feature 0x33
                var hSlider = _hSlider;
                if (hSlider != null && hSlider.IsValid && !_isStandby)
                {
                    bool hadInput = false;
                    while (true)
                    {
                        int retSlider = hSlider.ReadInputReport(ioSlider, 0);
                        if (retSlider == 0)
                        {
                            hadInput = true;
                            ParseSliderReport(ioSlider);
                        }
                        else if (retSlider == 7) // 7 = fizycznie odłączony
                        {
                            Log("[Hot-Plug] The 5 faders were taken off.");
                            hSlider.Dispose();
                            if (_hSlider == hSlider) _hSlider = null;
                            var d = ConnectedDevices.FirstOrDefault(x => x.ModuleType == MasterHubModuleType.Fader5);
                            if (d != null) d.IsConnected = false;
                            DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
                            Task.Run(SyncConnectedDevices);
                            break;
                        }
                        else
                        {
                            break;
                        }
                    }

                    // Fallback polling co 10 obiegów (~100ms), jeśli moduł nie przysłał raportu na przerwaniu
                    if (!hadInput && _hSlider == hSlider && hSlider.IsValid && loopCount % 10 == 0)
                    {
                        int rGet = hSlider.GetSliderValues(sliderPollBuf);
                        if (rGet == 0)
                        {
                            for (int s = 0; s < 5; s++)
                            {
                                byte val = FilterFaderValue(sliderPollBuf[s], _lastSliderValues[s]);
                                if (val != _lastSliderValues[s])
                                {
                                    _lastSliderValues[s] = val;
                                    _sliderValues[s] = val;
                                    int pct = Math.Clamp((int)val, 0, 100);
                                    SliderValueChanged?.Invoke(s, val, pct);
                                }
                            }
                        }
                    }
                }

                // 3. Sprawdzanie 2 rolek
                var hRoller = _hRoller;
                if (hRoller != null && hRoller.IsValid && !_isStandby)
                {
                    while (true)
                    {
                        int retRoller = hRoller.ReadInputReport(ioRoller, 0, out int rollerLength);
                        if (retRoller == 0)
                        {
                            int rOffset = -1;
                            // CoolTEK M0 Wheel/Knob format: [0x01, type, lenLow, lenHigh, pad0, pad1, Right, Left]
                            if (ioRoller[0] == 0x01 && rollerLength >= 8) rOffset = 6;
                            else if (ioRoller[0] == 0x00 && rollerLength >= 9 && ioRoller[1] == 0x01) rOffset = 7;
                            else if (ioRoller[0] == 0x02 && rollerLength >= 4) rOffset = 2;
                            else if (ioRoller[0] == 0x00 && rollerLength >= 5 && ioRoller[1] == 0x02) rOffset = 3;

                            if (rOffset >= 0 && rollerLength >= rOffset + 2)
                            {
                                // rOffset to Prawa rolka (Right), a rOffset + 1 to Lewa rolka (Left)
                                byte right = ioRoller[rOffset];
                                byte left = ioRoller[rOffset + 1];

                                if (left != 255)
                                {
                                    int dir = left == 0 ? +1 : -1;
                                    int factor = CalculateAccelFactor(ref _lastRollerTicks[0]);
                                    int delta = dir * factor;
                                    RollerRotated?.Invoke(0, delta);
                                    Log($"Left roller (#1) -> {(dir > 0 ? "UP (▲)" : "DOWN (▼)")} [x{factor}]");
                                }

                                if (right != 255)
                                {
                                    int dir = right == 0 ? +1 : -1;
                                    int factor = CalculateAccelFactor(ref _lastRollerTicks[1]);
                                    int delta = dir * factor;
                                    RollerRotated?.Invoke(1, delta);
                                    Log($"Right roller (#2) -> {(dir > 0 ? "UP (▲)" : "DOWN (▼)")} [x{factor}]");
                                }
                            }
                        }
                        else if (retRoller == 7) // 7 = fizycznie odłączony
                        {
                            Log("[Hot-Plug] The 2 rollers were taken off.");
                            hRoller.Dispose();
                            if (_hRoller == hRoller) _hRoller = null;
                            var d = ConnectedDevices.FirstOrDefault(x => x.ModuleType == MasterHubModuleType.RollerDial);
                            if (d != null) d.IsConnected = false;
                            DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
                            Task.Run(SyncConnectedDevices);
                            break;
                        }
                        else
                        {
                            break;
                        }
                    }
                }

                // 4. Sprawdzanie Stacji Bazowej (akcelerometr / orientacja sprzętowa)
                var hBase = _hBase;
                if (hBase != null && hBase.IsValid && !_isStandby)
                {
                    while (true)
                    {
                        int retBase = hBase.ReadInputReport(ioBase, 0, out int baseLength);
                        if (retBase == 0)
                        {
                            int val = -1;
                            for (int b = 0; b < Math.Min(baseLength - 3, 8); b++)
                            {
                                if (ioBase[b] == 0x2B)
                                {
                                    // Format raportu 0x2B: [0x2B, length, event_id, event_data, ...]
                                    // event_id 0x00 to Heartbeat (ignorujemy)
                                    // event_id 0x01 to Zmiana orientacji: 0x01 = Pozioma (Horizontal, płasko na biurku), 0x00 = Pionowa (Vertical, postawiona pionowo)
                                    byte eventId = ioBase[b + 2];
                                    if (eventId == 0x01 && b + 3 < baseLength)
                                    {
                                        byte orientByte = ioBase[b + 3];
                                        if (orientByte == 0x00 || orientByte == 0x01)
                                        {
                                            val = orientByte;
                                        }
                                    }
                                    break;
                                }
                            }

                            if (val >= 0)
                            {
                                var detectedOrient = (val == 1) ? DeckOrientation.Horizontal : DeckOrientation.Vertical;
                                SetHardwareOrientation(detectedOrient);
                            }
                        }
                        else if (retBase == 7) // 7 = fizycznie odłączony
                        {
                            Log("[Hot-Plug] The base was unplugged.");
                            hBase.Dispose();
                            if (_hBase == hBase) _hBase = null;
                            var d = ConnectedDevices.FirstOrDefault(x => x.ModuleType == MasterHubModuleType.BaseStation);
                            if (d != null) d.IsConnected = false;
                            DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
                            Task.Run(SyncConnectedDevices);
                            break;
                        }
                        else
                        {
                            break;
                        }
                    }

                    // Okresowa weryfikacja przez Feature Report 0x35 co ~120 cykli (~1.8 s)
                    if (loopCount % 120 == 0)
                    {
                        int rQuery = hBase.GetBaseOrientation(out var polledOrient);
                        if (rQuery == 0)
                        {
                            SetHardwareOrientation(polledOrient);
                        }
                    }
                }

                // 5. Sprawdzanie modułu 3 Pokręteł (Tag 0x2A)
                var hKnob = _hKnob;
                if (hKnob != null && hKnob.IsValid && !_isStandby)
                {
                    while (true)
                    {
                        int retKnob = hKnob.ReadInputReport(ioKnob, 0);
                        if (retKnob == 0)
                        {
                            ParseKnobReport(ioKnob);
                        }
                        else if (retKnob == 7) // 7 = fizycznie odłączony
                        {
                            Log("[Hot-Plug] The 3 knobs were taken off.");
                            hKnob.Dispose();
                            if (_hKnob == hKnob) _hKnob = null;
                            ReleaseHeldKnobs();
                            var d = ConnectedDevices.FirstOrDefault(x => x.ModuleType == MasterHubModuleType.Knob3);
                            if (d != null) d.IsConnected = false;
                            DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
                            Task.Run(SyncConnectedDevices);
                            break;
                        }
                        else
                        {
                            break;
                        }
                    }
                }

                // 6. Sprawdzanie modułu Dial IPS (Tag 0x44)
                var hDial = _hDial;
                if (hDial != null && hDial.IsValid && !_isStandby)
                {
                    while (true)
                    {
                        int retDial = hDial.ReadInputReport(ioDial, 0);
                        if (retDial == 0)
                        {
                            ParseDialReport(ioDial);
                        }
                        else if (retDial == 7) // 7 = fizycznie odłączony
                        {
                            Log("[Hot-Plug] The dial was taken off.");
                            try { hDial.SetDialSwMode(false); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
                            hDial.Dispose();
                            if (_hDial == hDial) _hDial = null;
                            ReleaseHeldDial();
                            var d = ConnectedDevices.FirstOrDefault(x => x.ModuleType == MasterHubModuleType.DialDisplay);
                            if (d != null) d.IsConnected = false;
                            DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
                            Task.Run(SyncConnectedDevices);
                            break;
                        }
                        else
                        {
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Error in the read loop: {ex.Message}");
            }

            loopCount++;

            // Adaptacyjny odstęp: ~100 Hz tylko gdy jest czego słuchać. W standby (ekrany wygaszone / blokada Windows)
            // albo bez żadnego modułu pętla nie czyta raportów, więc budzenie jej 100 razy na sekundę tylko zużywa prąd.
            bool noActiveInput = _isStandby ||
                (_hKeypad == null && _hSlider == null && _hRoller == null && _hBase == null && _hKnob == null && _hDial == null);
            Thread.Sleep(noActiveInput ? 100 : 10);
        }
    }

    public void ParseSliderReport(byte[] report)
    {
        if (report == null || report.Length < 11) return;

        int tagIdx = -1;
        for (int i = 0; i < Math.Min(report.Length - 10, 16); i++)
        {
            if (report[i] == 0x2A && i > 0 && (report[i - 1] == 0x01 || (i > 1 && report[i - 2] == 0x01)))
            {
                tagIdx = i;
                break;
            }
        }
        if (tagIdx < 0) return;
        if (report.Length < tagIdx + 10) return;

        byte eventId = report[tagIdx + 3]; // 0x02 (Ruch suwakiem)
        byte count = report[tagIdx + 4];   // 0x05 (5 suwaków)
        if (eventId == 0x02 && count == 0x05)
        {
            for (int s = 0; s < 5; s++)
            {
                byte raw = report[tagIdx + 5 + s];
                byte val = FilterFaderValue(raw, _lastSliderValues[s]);
                if (val != _lastSliderValues[s])
                {
                    _lastSliderValues[s] = val;
                    _sliderValues[s] = val;
                    int pct = Math.Clamp((int)val, 0, 100);
                    SliderValueChanged?.Invoke(s, val, pct);
                }
            }
        }
    }

    public void ParseKnobReport(byte[] report)
    {
        if (report == null || report.Length < 7) return;

        int tagIdx = -1;
        for (int i = 0; i < Math.Min(report.Length - 7, 16); i++)
        {
            if (report[i] == 0x2A && i > 0 && (report[i - 1] == 0x01 || (i > 1 && report[i - 2] == 0x01)))
            {
                tagIdx = i;
                break;
            }
        }
        if (tagIdx < 0) return;

        if (report.Length < tagIdx + 8) return;

        byte eventId = report[tagIdx + 3];
        byte k0 = report[tagIdx + 5];
        byte k1 = report[tagIdx + 6];
        byte k2 = report[tagIdx + 7];

        if (eventId == 0x00) // Rotation
        {
            // 0x01 = CW (+1), 0x00 = CCW (-1), 0xFF = no change
            byte[] vals = [k0, k1, k2];
            for (int k = 0; k < 3; k++)
            {
                if (vals[k] == 0x01)
                {
                    int factor = CalculateAccelFactor(ref _lastKnobTicks[k]);
                    int delta = +1 * factor;
                    KnobRotated?.Invoke(k, delta);
                    Log($"Knob #{k + 1} -> RIGHT (CW ▲) [x{factor}]");
                }
                else if (vals[k] == 0x00)
                {
                    int factor = CalculateAccelFactor(ref _lastKnobTicks[k]);
                    int delta = -1 * factor;
                    KnobRotated?.Invoke(k, delta);
                    Log($"Knob #{k + 1} -> LEFT (CCW ▼) [x{factor}]");
                }
            }
        }
        else if (eventId == 0x03) // Click
        {
            // 0x01 = pressed, 0x00 = released
            byte[] states = [k0, k1, k2];
            for (int k = 0; k < 3; k++)
            {
                bool isDown = states[k] == 0x01;
                if (isDown != _knobPressedStates[k])
                {
                    _knobPressedStates[k] = isDown;
                    KnobPressed?.Invoke(k, isDown);
                    Log($"Knob #{k + 1} -> {(isDown ? "DOWN" : "UP")}");
                }
            }
        }
    }

    public void ParseDialReport(byte[] report)
    {
        if (report == null || report.Length < 6) return;

        int tagIdx = -1;
        for (int i = 0; i < Math.Min(report.Length - 5, 16); i++)
        {
            if (report[i] == 0x44 && i > 0 && (report[i - 1] == 0x01 || (i > 1 && report[i - 2] == 0x01)))
            {
                tagIdx = i;
                break;
            }
        }
        if (tagIdx < 0) return;

        if (report.Length < tagIdx + 6) return;

        byte eventId = report[tagIdx + 3];
        byte data = report[tagIdx + 5];

        if (eventId == 0x03) // Rotation
        {
            // dir: 0 = CW (+1), 1 = CCW (-1)
            int dir = (data == 0) ? +1 : -1;
            int factor = CalculateAccelFactor(ref _lastDialTicks);
            int delta = dir * factor;
            DialRotated?.Invoke(delta);
            Log($"Dial -> {(dir > 0 ? "RIGHT (CW ▲)" : "LEFT (CCW ▼)")} [x{factor}]");
        }
        else if (eventId == 0x04) // Click
        {
            // state: 1 = pressed, 0 = released
            bool isDown = data == 1;
            if (isDown != _dialPressed)
            {
                _dialPressed = isDown;
                DialPressed?.Invoke(isDown);
                Log($"Dial -> button {(isDown ? "DOWN" : "UP")}");
            }
        }
    }

    private Task HotPlugBackgroundLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (token.WaitHandle.WaitOne(2000))
                    break;
                SyncConnectedDevices();
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex)
            {
                Log($"Error in the hot-plug loop: {ex.Message}");
            }
        }
        return Task.CompletedTask;
    }

    private void DisconnectAll()
    {
        _leds.Clear();
        if (_hKeypad != null)
        {
            // Release waits (bounded) for a picture in flight, then hands the module back; nothing is sent afterwards.
            var step = Stopwatch.StartNew();
            int r = 0;
            try { r = _hKeypad.Release(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
            _hKeypad.Dispose();
            _hKeypad = null;
            Log($"Handing back the 15 keys: result {r}, {step.ElapsedMilliseconds} ms.");
        }

        _hSlider?.Dispose();
        _hSlider = null;

        _hRoller?.Dispose();
        _hRoller = null;

        _hBase?.Dispose();
        _hBase = null;

        _hKnob?.Dispose();
        _hKnob = null;

        if (_hDial != null)
        {
            var step = Stopwatch.StartNew();
            int r = 0;
            try { r = _hDial.Release(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
            _hDial.Dispose();
            _hDial = null;
            Log($"Handing back the dial: result {r}, {step.ElapsedMilliseconds} ms.");
        }
    }

    public virtual void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (ActiveInstance == this) ActiveInstance = null;

        try
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.SessionEnding -= OnSessionEnding;
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        _hotPlugCts?.Cancel();
        _cts.Cancel();
        // A poll thread that is still blocked (e.g. in a USB read) would touch a disposed token source: leave it to the GC then.
        bool pollStopped = _pollThread?.Join(500) ?? true;
        if (pollStopped)
        {
            _hotPlugCts?.Dispose();
            _cts.Dispose();
        }

        EnterStandby();
        Thread.Sleep(200);
        _leds.Dispose();
        // A search that is just taking a module over would leave it in software mode: wait for it, but do not hang the exit.
        bool searchDone = _syncLock.TryEnter(TimeSpan.FromSeconds(3));
        try
        {
            if (HandBackOnExit) RestoreScreenBrightness();
            DisconnectAll();
        }
        finally
        {
            if (searchDone) _syncLock.Exit();
        }
        Log("All modules are in standby and disconnected.");
    }

    /// <summary>
    /// Wygasza wszystkie podłączone moduły MasterHub (zarówno przez aktywną instancję, jak i bezpośrednie połączenie USB).
    /// Wywoływane przy czystym wyjściu, obsłudze awarii/crashu oraz przez proces strażnika (Watchdog).
    /// </summary>
    public static void ExtinguishAllHardware()
    {
        try
        {
            if (ActiveInstance != null && !ActiveInstance._disposed)
            {
                ActiveInstance.EnterStandby();
                Thread.Sleep(100);
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        try
        {
            Native.MasterHubUsbTransport.ExtinguishAllConnectedDevices();
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }
}
