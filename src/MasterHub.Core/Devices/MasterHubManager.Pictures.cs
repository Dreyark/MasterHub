using System;
using System.Diagnostics;
using MasterHub.Core.Models;
using MasterHub.Core.Native;

namespace MasterHub.Core.Devices;

/// <summary>How pictures go to the keys and the dial (P-07), and what the search for modules costs (P-08).</summary>
public partial class MasterHubManager
{
    private volatile bool _overlapPictures;

    public bool OverlapPictures
    {
        get => _overlapPictures;
        set
        {
            _overlapPictures = value;
            if (_hKeypad is { } keys) keys.OverlapPictures = value;
            if (_hDial is { } dial) dial.OverlapPictures = value;
        }
    }

    private MasterHubDeviceHandle? OpenPictureModule(DeviceInfo dev)
    {
        var module = OpenModule(dev);
        if (module != null) module.OverlapPictures = _overlapPictures;
        return module;
    }

    public int ShowTestPicture(int key, byte[] jpeg, bool? overlap = null)
    {
        if (_disposed || _isStandby || !_holds.IsHeld(MasterHubModuleType.KeyDeck15) || _hKeypad is not { IsValid: true } keys) return 7;
        if (key >= 15 || jpeg is not { Length: > 0 }) return -1;

        lock (_keypadLock)
        {
            _keyImages.Clear();
            keys.OverlapPictures = overlap ?? _overlapPictures;
            try
            {
                return key < 0 ? keys.DisplayPanoramicPicture(jpeg, jpeg.Length) : keys.DisplayPictureOnButton((byte)key, jpeg, jpeg.Length);
            }
            finally
            {
                keys.OverlapPictures = _overlapPictures;
            }
        }
    }

    public TimeSpan MeasureModuleSearch()
    {
        lock (_syncLock)
        {
            long start = Stopwatch.GetTimestamp();
            ScanUsbDevices();
            return Stopwatch.GetElapsedTime(start);
        }
    }
}
