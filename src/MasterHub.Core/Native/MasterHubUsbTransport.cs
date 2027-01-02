using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using MasterHub.Core.Models;

namespace MasterHub.Core.Native;

/// <summary>
/// Managed wrapper around a Win32 USB HID device handle for Cooler Master MasterHub hardware modules.
/// Provides non-blocking asynchronous input reading and robust feature/output report transmission.
/// </summary>
public sealed partial class MasterHubDeviceHandle : IDisposable
{
    private const uint ERROR_IO_PENDING = 997;
    private const uint ERROR_OPERATION_ABORTED = 995;
    private const uint ERROR_DEVICE_NOT_CONNECTED = 1167;
    private const uint WAIT_OBJECT_0 = 0x00000000;
    private const uint WAIT_TIMEOUT = 0x00000102;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(
        SafeFileHandle hFile,
        IntPtr lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(
        SafeFileHandle hFile,
        IntPtr lpBuffer,
        uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(
        SafeFileHandle hFile,
        IntPtr lpOverlapped,
        out uint lpNumberOfBytesTransferred,
        bool bWait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ResetEvent(IntPtr hEvent);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_SetFeature(SafeFileHandle HidDeviceObject, byte[] lpReportBuffer, int ReportBufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetFeature(SafeFileHandle HidDeviceObject, byte[] lpReportBuffer, int ReportBufferLength);

    private readonly SafeFileHandle _handle;
    private readonly ushort _vendorId;
    private readonly ushort _productId;
    private readonly string _serialNumber;
    private readonly string _devicePath;

    private readonly ConcurrentQueue<byte[]> _inputQueue = new();
    private readonly AutoResetEvent _dataAvailableEvent = new(false);
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _readThread;
    private readonly System.Threading.Lock _writeLock = new();
    // Held for the whole of one picture (all its chunks back-to-back) so that a hand-back or any other
    // report can never land in the middle of a picture transfer.
    private readonly System.Threading.Lock _pictureLock = new();
    private readonly ModuleSoftwareState _state;
    private int _guardLogged;
    private readonly IntPtr _writeEvent;
    private IntPtr _readBuffer;
    private IntPtr _readOverlapped;
    private IntPtr _writeBuffer;
    private IntPtr _writeOverlapped;

    private volatile bool _isDisconnected = false;
    private bool _disposed = false;

    public ushort VendorId => _vendorId;
    public ushort ProductId => _productId;
    public string SerialNumber => _serialNumber;
    public string DevicePath => _devicePath;
    public bool IsValid => !_disposed && !_isDisconnected && _handle != null && !_handle.IsInvalid && !_handle.IsClosed;
    public bool IsDisconnected => _isDisconnected;

    /// <summary>Software-mode / hand-back state of this module (see <see cref="ModuleSoftwareState"/>).</summary>
    public ModuleSoftwareState State => _state;
    public bool IsSoftwareMode => _state.IsSoftwareMode;
    public bool IsReleased => _state.IsReleased;

    /// <summary>Result code returned for reports sent after the module has been handed back.</summary>
    public const int ResultReleased = 8;

    /// <summary>Result code returned by a feature read that was refused (keys/dial outside software mode).</summary>
    public const int ResultReadRefused = 9;

    public event Action<byte[]>? ReportReceived;

    public MasterHubDeviceHandle(SafeFileHandle handle, ushort vendorId, ushort productId, string serialNumber, string devicePath)
    {
        _handle = handle;
        _vendorId = vendorId;
        _productId = productId;
        _serialNumber = serialNumber;
        _devicePath = devicePath;
        _state = new ModuleSoftwareState(productId);

        _readBuffer = Marshal.AllocHGlobal(64);
        _readOverlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
        _writeBuffer = Marshal.AllocHGlobal(320);
        _writeOverlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());

        for (int i = 0; i < 64; i++) Marshal.WriteByte(_readBuffer, i, 0);
        for (int i = 0; i < Marshal.SizeOf<NativeOverlapped>(); i++) Marshal.WriteByte(_readOverlapped, i, 0);
        for (int i = 0; i < 320; i++) Marshal.WriteByte(_writeBuffer, i, 0);
        for (int i = 0; i < Marshal.SizeOf<NativeOverlapped>(); i++) Marshal.WriteByte(_writeOverlapped, i, 0);

        _writeEvent = CreateEvent(IntPtr.Zero, true, false, null);

        _readThread = new Thread(ReadWorker)
        {
            IsBackground = true,
            Name = $"MasterHub-Reader-0x{productId:X4}",
            Priority = ThreadPriority.AboveNormal
        };
        _readThread.Start();
    }

    private void ReadWorker()
    {
        IntPtr hEvent = CreateEvent(IntPtr.Zero, true, false, null);
        if (hEvent == IntPtr.Zero) return;

        try
        {
            while (!_cts.Token.IsCancellationRequested && !_disposed && !_handle.IsInvalid && !_handle.IsClosed)
            {
                // Re-zero the overlapped structure and re-arm hEvent before every ReadFile
                for (int i = 0; i < 24; i++) Marshal.WriteByte(_readOverlapped, i, 0);
                Marshal.WriteIntPtr(_readOverlapped, 24, hEvent);
                ResetEvent(hEvent);

                uint bytesRead = 0;
                bool readSuccess = ReadFile(_handle, _readBuffer, 64, out bytesRead, _readOverlapped);

                if (!readSuccess)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == (int)ERROR_IO_PENDING)
                    {
                        while (!_cts.Token.IsCancellationRequested && !_disposed && !_handle.IsClosed)
                        {
                            uint waitRes = WaitForSingleObject(hEvent, 50);
                            if (waitRes == WAIT_OBJECT_0)
                            {
                                if (GetOverlappedResult(_handle, _readOverlapped, out bytesRead, false))
                                {
                                    readSuccess = true;
                                }
                                else
                                {
                                    int err = Marshal.GetLastWin32Error();
                                    if (err == (int)ERROR_DEVICE_NOT_CONNECTED || err == 6 || err == 2)
                                    {
                                        _isDisconnected = true;
                                    }
                                }
                                break;
                            }
                            else if (waitRes == WAIT_TIMEOUT)
                            {
                                continue;
                            }
                            else
                            {
                                break;
                            }
                        }

                        if (!readSuccess && (_cts.Token.IsCancellationRequested || _disposed))
                        {
                            // wait for the cancelled read to end: Dispose frees the buffer it would still write to
                            CancelIoEx(_handle, _readOverlapped);
                            GetOverlappedResult(_handle, _readOverlapped, out _, true);
                            break;
                        }
                    }
                    else
                    {
                        if (error == (int)ERROR_DEVICE_NOT_CONNECTED || error == 6 || error == 2)
                        {
                            _isDisconnected = true;
                            break;
                        }
                        Thread.Sleep(10);
                        continue;
                    }
                }

                if (readSuccess && bytesRead > 0)
                {
                    byte[] packet = new byte[bytesRead];
                    Marshal.Copy(_readBuffer, packet, 0, (int)bytesRead);

                    while (_inputQueue.Count >= 128)
                    {
                        _inputQueue.TryDequeue(out _);
                    }

                    _inputQueue.Enqueue(packet);
                    _dataAvailableEvent.Set();

                    try
                    {
                        ReportReceived?.Invoke(packet);
                    }
                    catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
                }
            }
        }
        catch
        {
            _isDisconnected = true;
        }
        finally
        {
            CloseHandle(hEvent);
        }
    }

    /// <summary>
    /// Forgets every input report that is still waiting. The reader thread keeps queueing while the deck sleeps, and what was
    /// pressed on a locked PC must not run once it is unlocked.
    /// </summary>
    public void DiscardPendingInput() => _inputQueue.Clear();

    /// <summary>Tests: takes the feature reports instead of the device (a pipe that stands in for a module has none).</summary>
    internal Func<byte[], int>? FeatureSink { get; set; }

    /// <summary>Tests: answers the feature reads instead of the device (fills the report, returns the result). The guard above it still decides.</summary>
    internal Func<byte[], int>? FeatureSource { get; set; }

    public int ReadInputReport(byte[] buffer, int timeoutMs = 0) => ReadInputReport(buffer, timeoutMs, out _);

    /// <summary>
    /// Copies the next queued input report into <paramref name="buffer"/> and clears the rest of it, so that bytes of an
    /// earlier, longer report are never parsed again. <paramref name="length"/> is the length of this report.
    /// </summary>
    public int ReadInputReport(byte[] buffer, int timeoutMs, out int length)
    {
        length = 0;
        if (_disposed || _isDisconnected || _handle.IsInvalid || _handle.IsClosed)
        {
            return 7; // Disconnected
        }

        if (_inputQueue.TryDequeue(out var packet))
        {
            length = CopyReport(packet, buffer);
            return 0; // Success
        }

        if (timeoutMs > 0)
        {
            if (_dataAvailableEvent.WaitOne(timeoutMs))
            {
                if (_inputQueue.TryDequeue(out packet))
                {
                    length = CopyReport(packet, buffer);
                    return 0;
                }
            }
        }

        return 2; // Timeout / No data pending
    }

    internal static int CopyReport(byte[] packet, byte[] buffer)
    {
        int length = Math.Min(buffer.Length, packet.Length);
        Buffer.BlockCopy(packet, 0, buffer, 0, length);
        Array.Clear(buffer, length, buffer.Length - length);
        return length;
    }

    public int WriteOutputReport(byte[] report)
    {
        if (_disposed || _isDisconnected || _handle.IsInvalid || _handle.IsClosed)
        {
            return 7;
        }

        if (_state.IsReleased)
        {
            return ResultReleased;
        }

        if (IsForbiddenReport(report))
        {
            Debug.WriteLine($"[SECURITY] Zablokowano niebezpieczny rozkaz HID Output Report: ID=0x{report[0]:X2}, CMD=0x{report[1]:X2}");
            return -1;
        }

        lock (_writeLock)
        {
            if (_writeEvent == IntPtr.Zero || _writeBuffer == IntPtr.Zero || _writeOverlapped == IntPtr.Zero) return -1;
            ResetEvent(_writeEvent);

            int writeLen = Math.Min(report.Length, 320);
            Marshal.Copy(report, 0, _writeBuffer, writeLen);

            // Zero out overlapped structure and set event handle
            Marshal.StructureToPtr(default(NativeOverlapped), _writeOverlapped, false);
            Marshal.WriteIntPtr(_writeOverlapped, IntPtr.Size * 2 + 8, _writeEvent);

            uint written = 0;
            bool ok = WriteFile(_handle, _writeBuffer, (uint)writeLen, out written, _writeOverlapped);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == (int)ERROR_IO_PENDING)
                {
                    uint wait = WaitForSingleObject(_writeEvent, 2000);
                    if (wait == WAIT_OBJECT_0)
                    {
                        ok = GetOverlappedResult(_handle, _writeOverlapped, out written, false);
                    }
                    else
                    {
                        CancelIoEx(_handle, _writeOverlapped);
                        GetOverlappedResult(_handle, _writeOverlapped, out _, true);
                        return 2; // Timeout
                    }
                }
                else
                {
                    if (err == (int)ERROR_DEVICE_NOT_CONNECTED || err == 6 || err == 2)
                    {
                        _isDisconnected = true;
                    }
                    return err;
                }
            }

            return ok && written == writeLen ? 0 : -1;
        }
    }

    public int SetFeatureReport(byte[] report) => SetFeatureReportCore(report, allowWhenReleased: false);

    private int SetFeatureReportCore(byte[] report, bool allowWhenReleased)
    {
        if (_disposed || _isDisconnected || _handle.IsInvalid || _handle.IsClosed)
        {
            return 7;
        }

        if (_state.IsReleased && !allowWhenReleased)
        {
            return ResultReleased;
        }

        if (IsForbiddenReport(report))
        {
            Debug.WriteLine($"[SECURITY] Zablokowano niebezpieczny rozkaz HID Feature Report: ID=0x{report[0]:X2}, CMD=0x{report[1]:X2}");
            return -1;
        }

        if (FeatureSink != null) return FeatureSink(report);

        lock (_writeLock)
        {
            bool ok = HidD_SetFeature(_handle, report, report.Length);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == (int)ERROR_DEVICE_NOT_CONNECTED || err == 6 || err == 2)
                {
                    _isDisconnected = true;
                }
                return err;
            }
            return 0;
        }
    }

    public int GetFeatureReport(byte[] report)
    {
        if (_disposed || _isDisconnected || _handle.IsInvalid || _handle.IsClosed)
        {
            return 7;
        }

        if (!_state.MayReadFeatures)
        {
            // Reading a feature report from keys/dial in hardware mode wedges the module until its power is cycled.
            if (Interlocked.Exchange(ref _guardLogged, 1) == 0)
            {
                Debug.WriteLine($"[SECURITY] Refused to read a feature report from module 0x{_productId:X4} outside software mode (it can hang the firmware).");
            }
            return _state.IsReleased ? ResultReleased : ResultReadRefused;
        }

        if (FeatureSource != null) return FeatureSource(report);

        lock (_writeLock)
        {
            bool ok = HidD_GetFeature(_handle, report, report.Length);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == (int)ERROR_DEVICE_NOT_CONNECTED || err == 6 || err == 2)
                {
                    _isDisconnected = true;
                }
                return err;
            }
            return 0;
        }
    }

    /// <summary>
    /// Filtr bezpieczeństwa sprzętowego (Safety Guard).
    /// Blokuje wysyłanie niebezpiecznych rozkazów mogących uszkodzić kontroler lub zużyć pamięć flash:
    /// - Update firmware / Test firmware recovery / Factory reset
    /// - Set serial number (zamazanie fabrycznych numerów seryjnych modułów)
    /// - Calibrate_Direction (0x02 0x2F - nieodwracalne zniszczenie fabrycznej kalibracji sensora stacji bazowej)
    /// - Save screen picture to flash (0x02 0x38, 0x02 0x47 - degradacja komórek pamięci SPI flash)
    /// </summary>
    public static bool IsForbiddenReport(byte[] report)
    {
        if (report == null || report.Length < 2) return false;
        byte id = report[0];
        byte cmd = report[1];

        return (id == 0x02 && cmd == 0x2A) || // Update firmware (M0)
               (id == 0x02 && cmd == 0x2B) || // Set serial number (M0)
               (id == 0x02 && cmd == 0x31) || // Save factory data (M0)
               (id == 0x02 && cmd == 0x49) || // Test firmware recovery (M0)
               (id == 0x02 && cmd == 0x4A) || // Test factory reset (M0)
               (id == 0x02 && cmd == 0x2F) || // Recalibrate base tilt sensor (Calibrate_Direction)
               (id == 0x02 && cmd == 0x34) || // Update firmware (Keys)
               (id == 0x03 && cmd == 0x35) || // Set serial number (Keys)
               (id == 0x03 && cmd == 0x39) || // Test firmware recovery (Keys)
               (id == 0x03 && cmd == 0x3C) || // Save factory data (Keys)
               (id == 0x03 && cmd == 0x3D) || // Test factory reset (Keys)
               (id == 0x03 && cmd == 0x3E) || // Test animation recovery (Keys)
               (id == 0x02 && cmd == 0x38) || // Save screen picture to flash (Keys)
               (id == 0x02 && cmd == 0x44) || // Update firmware (Dial)
               (id == 0x03 && cmd == 0x45) || // Set serial number (Dial)
               (id == 0x03 && cmd == 0x48) || // Test firmware recovery (Dial)
               (id == 0x03 && cmd == 0x4B) || // Save factory data (Dial)
               (id == 0x03 && cmd == 0x4C) || // Test factory reset (Dial)
               (id == 0x03 && cmd == 0x4D) || // Test animation recovery (Dial)
               (id == 0x02 && cmd == 0x47);   // Save screen picture to flash (Dial)
    }

    // High-Level Key Deck 15 (M4315) Protocol Helpers
    public int SetSwMode(bool isSoftwareMode)
    {
        int res = SetFeatureReport(ReportBuilders.SetSoftwareMode(isSoftwareMode));
        _state.OnSoftwareModeSent(isSoftwareMode, res);
        return res;
    }

    /// <summary>
    /// Wartość 0 powoduje zawieszenie MCU klawiszy (I/O Timeout) wymagające fizycznego odłączenia USB.
    /// Bezpieczny zakres minimalny to 1 (wygaszenie realizuje się przez czarny obraz lub FillScreen).
    /// </summary>
    public int AdjustBacklight(byte brightness) => SetFeatureReport(ReportBuilders.KeyBacklight(brightness));

    /// <summary>
    /// Błyskawiczne wypełnienie całego ekranu klawiszy (wszystkie 15 przycisków) jednym kolorem RGB w pojedynczym raporcie.
    /// </summary>
    public int FillScreen(byte r, byte g, byte b) => SetFeatureReport(ReportBuilders.FillKeyScreen(r, g, b));

    public int DisplayColorOnButton(byte buttonId, byte r, byte g, byte b) =>
        SetFeatureReport(ReportBuilders.FillSingleKey(buttonId, r, g, b));

    public int DisplayPictureOnButton(byte buttonId, byte[] jpegBuf, int bufLen) =>
        SendPicture(ReportBuilders.OpcodeKeyPicture, buttonId, jpegBuf, bufLen);

    /// <summary>
    /// Przesyła pełnopanelowy obraz panoramiczny 480x272 JPEG do wszystkich 15 ekranów LCD jednocześnie
    /// za pomocą sprzętowego rozkazu 0x35 (11 ms transfer bez tearingu).
    /// </summary>
    public int DisplayPanoramicPicture(byte[] jpegBuf, int bufLen) =>
        SendPicture(ReportBuilders.OpcodePanoramaPicture, 0, jpegBuf, bufLen);

    /// <summary>
    /// Sends one picture as 320-byte chunks. All chunks go back-to-back under <c>_pictureLock</c>, so a hand-back
    /// (<see cref="Release"/>) waits for the picture instead of landing inside it, and nothing is sent once released.
    /// </summary>
    private int SendPicture(byte opcode, byte tag, byte[] jpegBuf, int bufLen)
    {
        int total = Math.Min(jpegBuf.Length, bufLen);
        if (_overlapPictures) return SendPictureOverlapped(opcode, tag, jpegBuf, total);
        int remaining = total;
        ushort chunkIndex = 0;
        byte[] report = ReportBuilders.NewPictureReport(opcode, tag);

        lock (_pictureLock)
        {
            while (remaining > 0)
            {
                if (_state.IsReleased) return ResultReleased;

                int chunkLen = Math.Min(remaining, ReportBuilders.PictureChunkMax);
                bool isLast = remaining <= ReportBuilders.PictureChunkMax;
                ReportBuilders.FillPictureChunk(report, chunkIndex, jpegBuf, total - remaining, chunkLen, isLast);

                int res = WriteOutputReport(report);
                if (res != 0) return res;

                chunkIndex++;
                remaining -= chunkLen;
            }
        }

        return 0;
    }

    /// <summary>
    /// Hands the module back to its firmware and makes the handle inert: waits (bounded) for a picture that is being
    /// sent, sets the <c>released</c> flag, then sends the hardware-mode command. <b>Nothing is sent afterwards.</b>
    /// Reason (observed 2026-10-13/14): a picture sent after the hand-back, or an app that quit before the hand-back
    /// finished, left the dial refusing commands at the next start.
    /// </summary>
    /// <returns>The result of the hand-back command (0 = success; also 0 for modules without a software mode).</returns>
    public int Release(int waitForPictureMs = 1500)
    {
        if (_state.IsReleased) return 0;

        bool locked = _pictureLock.TryEnter(TimeSpan.FromMilliseconds(Math.Max(0, waitForPictureMs)));
        try
        {
            if (_state.IsReleased) return 0;

            byte[]? handBack = _productId switch
            {
                0x01FE => ReportBuilders.SetSoftwareMode(false),
                0x0206 => ReportBuilders.SetDialSoftwareMode(false),
                _ => null
            };

            // Set the flag first so concurrent senders stop immediately; the hand-back itself bypasses it.
            _state.MarkReleased();

            return handBack == null ? 0 : SetFeatureReportCore(handBack, allowWhenReleased: true);
        }
        finally
        {
            if (locked) _pictureLock.Exit();
        }
    }

    // High-Level M0 (Base Station, Fader, Roller) Protocol Helpers
    public int AdjustLedMode(byte deviceType, byte ledIndex, byte mode, bool saveFw) =>
        WriteOutputReport(ReportBuilders.LedMode(deviceType, ledIndex, mode, saveFw));

    public int AdjustLedColor(byte deviceType, byte ledIndex, byte r, byte g, byte b, bool saveFw) =>
        WriteOutputReport(ReportBuilders.LedColor(deviceType, ledIndex, r, g, b, saveFw));

    public int AdjustLedBrightness(byte deviceType, byte ledIndex, byte brightness) =>
        WriteOutputReport(ReportBuilders.LedBrightness(deviceType, ledIndex, brightness));

    public int AdjustLedSpeed(byte speed) => WriteOutputReport(ReportBuilders.LedSpeed(speed));

    // High-Level 3 Knobs (M003K / 0x0202) Protocol Helpers
    public int SetKnobLedMode(byte knobIndex, byte mode, bool persist = false)
    {
        return AdjustLedMode(2, knobIndex, mode, persist);
    }

    public int SetKnobLedColor(byte knobIndex, byte r, byte g, byte b, bool persist = false)
    {
        return AdjustLedColor(2, knobIndex, r, g, b, persist);
    }

    public int SetKnobLedBrightness(byte knobIndex, byte brightness)
    {
        return AdjustLedBrightness(2, knobIndex, brightness);
    }

    public int SetKnobLedSpeed(byte speed)
    {
        return AdjustLedSpeed(speed);
    }

    // High-Level Dial with IPS Display (M131E / 0x0206) Protocol Helpers
    /// <summary>
    /// Aktywuje tryb oprogramowania (Software Mode) dla pokrętła z ekranem IPS (0x0206).
    /// WAŻNE: Wymagane natychmiast po połączeniu, aby zapobiec zawieszeniu MCU!
    /// </summary>
    public int SetDialSwMode(bool isSoftwareMode)
    {
        int res = SetFeatureReport(ReportBuilders.SetDialSoftwareMode(isSoftwareMode));
        _state.OnSoftwareModeSent(isSoftwareMode, res);
        return res;
    }

    /// <summary>
    /// Regulacja jasności podświetlenia ekranu IPS 240x240 (0..100%).
    /// Wartość 0 powoduje zablokowanie kontrolera Dial IPS (I/O Timeout). Bezpieczna minimalna wartość to 1.
    /// </summary>
    public int AdjustDialBacklight(byte brightness) => SetFeatureReport(ReportBuilders.DialBacklight(brightness));

    /// <summary>
    /// Wypełnienie ekranu IPS jednolitym kolorem RGB.
    /// </summary>
    public int FillDialColor(byte r, byte g, byte b) => SetFeatureReport(ReportBuilders.FillDialScreen(r, g, b));

    /// <summary>
    /// Przesyła obraz 240x240 JPEG do okrągłego ekranu IPS za pomocą rozkazu 0x45 (pakiety 320 B, 312 B payloadu).
    /// </summary>
    public int DisplayPictureOnDial(byte[] jpegBuf, int bufLen) =>
        SendPicture(ReportBuilders.OpcodeDialPicture, 0, jpegBuf, bufLen);

    public int GetSliderValues(byte[] buf)
    {
        byte[] rep = new byte[32];
        rep[0] = 0x33;
        int res = GetFeatureReport(rep);
        if (res == 0 && buf != null)
        {
            Buffer.BlockCopy(rep, 2, buf, 0, Math.Min(buf.Length, 5));
        }
        return res;
    }

    public int GetBaseOrientation(out DeckOrientation orientation)
    {
        orientation = DeckOrientation.Horizontal;
        byte[] rep = new byte[32];
        rep[0] = 0x35;
        int res = GetFeatureReport(rep);
        if (res == 0)
        {
            // Feature Report 0x35 format: [0x35, 0x00, value, ...]
            // Przełącznik przechylenia stacji bazowej (tilt sensor):
            // 1 = płasko poziomo na biurku (Horizontal, kąt obrotu 0°)
            // 0 = postawiona pionowo na podstawce (Vertical, kąt obrotu 90° lub 180°)
            byte val = rep.Length > 2 ? rep[2] : (byte)0;
            orientation = (val == 1) ? DeckOrientation.Horizontal : DeckOrientation.Vertical;
        }
        return res;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _cts.Cancel();
            _dataAvailableEvent.Set();
            if (_handle != null && !_handle.IsInvalid && !_handle.IsClosed)
            {
                CancelIoEx(_handle, IntPtr.Zero);
            }
            _readThread.Join(500);
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        if (_writeEvent != IntPtr.Zero)
        {
            CloseHandle(_writeEvent);
        }

        if (_readBuffer != IntPtr.Zero) { Marshal.FreeHGlobal(_readBuffer); _readBuffer = IntPtr.Zero; }
        if (_readOverlapped != IntPtr.Zero) { Marshal.FreeHGlobal(_readOverlapped); _readOverlapped = IntPtr.Zero; }
        if (_writeBuffer != IntPtr.Zero) { Marshal.FreeHGlobal(_writeBuffer); _writeBuffer = IntPtr.Zero; }
        if (_writeOverlapped != IntPtr.Zero) { Marshal.FreeHGlobal(_writeOverlapped); _writeOverlapped = IntPtr.Zero; }

        _handle?.Dispose();
        _cts.Dispose();
        _dataAvailableEvent.Dispose();
    }
}

/// <summary>
/// Native Win32 USB HID transport for discovering and managing Cooler Master MasterHub modular devices.
/// Completely open-source, eliminating any need for vendor DLLs or installation paths.
/// </summary>
public static class MasterHubUsbTransport
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const int DIGCF_PRESENT = 0x00000002;
    private const int DIGCF_DEVICEINTERFACE = 0x00000010;

    private static readonly Guid GUID_DEVINTERFACE_HID = new("4D1E55B2-F16F-11CF-88CB-001111000030");

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, int Flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr DeviceInfoSet,
        IntPtr DeviceInfoData,
        ref Guid InterfaceClassGuid,
        int MemberIndex,
        ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr DeviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData,
        IntPtr DeviceInterfaceDetailData,
        int DeviceInterfaceDetailDataSize,
        ref int RequiredSize,
        IntPtr DeviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetAttributes(SafeFileHandle HidDeviceObject, ref HIDD_ATTRIBUTES Attributes);

    [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetSerialNumberString(SafeFileHandle HidDeviceObject, StringBuilder Buffer, int BufferLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    public static MasterHubDeviceHandle? ConnectDevice(ushort vid, ushort pid, string? serialNumber = null)
    {
        if (TestCopy.IsOn) return null;   // the real deck belongs to the app in use
        Guid hidGuid = GUID_DEVINTERFACE_HID;
        IntPtr hDevInfo = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (hDevInfo == IntPtr.Zero || hDevInfo == (IntPtr)(-1)) return null;

        int index = 0;
        SP_DEVICE_INTERFACE_DATA interfaceData = new() { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };

        try
        {
            while (SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref hidGuid, index++, ref interfaceData))
            {
                int requiredSize = 0;
                SetupDiGetDeviceInterfaceDetail(hDevInfo, ref interfaceData, IntPtr.Zero, 0, ref requiredSize, IntPtr.Zero);
                if (requiredSize == 0) continue;

                IntPtr detailBuffer = Marshal.AllocHGlobal(requiredSize);
                try
                {
                    Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(hDevInfo, ref interfaceData, detailBuffer, requiredSize, ref requiredSize, IntPtr.Zero))
                    {
                        IntPtr pPath = new(detailBuffer.ToInt64() + 4);
                        string? devicePath = Marshal.PtrToStringAuto(pPath);
                        if (devicePath == null) continue;

                        string vidStr = $"vid_{vid:x4}";
                        string pidStr = $"pid_{pid:x4}";
                        if (!devicePath.Contains(vidStr, StringComparison.OrdinalIgnoreCase) ||
                            !devicePath.Contains(pidStr, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var handle = CreateFile(
                            devicePath,
                            GENERIC_READ | GENERIC_WRITE,
                            FILE_SHARE_READ | FILE_SHARE_WRITE,
                            IntPtr.Zero,
                            OPEN_EXISTING,
                            FILE_FLAG_OVERLAPPED,
                            IntPtr.Zero);

                        if (handle.IsInvalid) continue;

                        HIDD_ATTRIBUTES attr = new() { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                        if (!HidD_GetAttributes(handle, ref attr) || attr.VendorID != vid || attr.ProductID != pid)
                        {
                            handle.Dispose();
                            continue;
                        }

                        StringBuilder sb = new(256);
                        string devSerial = HidD_GetSerialNumberString(handle, sb, 256) ? sb.ToString().Trim() : string.Empty;

                        if (!string.IsNullOrEmpty(serialNumber))
                        {
                            bool serialMatches = !string.IsNullOrEmpty(devSerial) && string.Equals(devSerial, serialNumber, StringComparison.OrdinalIgnoreCase);
                            bool pathMatches = devicePath.Contains(serialNumber, StringComparison.OrdinalIgnoreCase);
                            if (!serialMatches && !pathMatches)
                            {
                                handle.Dispose();
                                continue;
                            }
                        }

                        return new MasterHubDeviceHandle(handle, vid, pid, devSerial, devicePath);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDevInfo);
        }

        return null;
    }

    public static List<DeviceInfo> ScanDevices()
    {
        var list = new List<DeviceInfo>();
        if (TestCopy.IsOn) return list;   // opens every module to ask for its number
        Guid hidGuid = GUID_DEVINTERFACE_HID;
        IntPtr hDevInfo = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (hDevInfo == IntPtr.Zero || hDevInfo == (IntPtr)(-1)) return list;

        int index = 0;
        SP_DEVICE_INTERFACE_DATA interfaceData = new() { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
        var seenSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            while (SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref hidGuid, index++, ref interfaceData))
            {
                int requiredSize = 0;
                SetupDiGetDeviceInterfaceDetail(hDevInfo, ref interfaceData, IntPtr.Zero, 0, ref requiredSize, IntPtr.Zero);
                if (requiredSize == 0) continue;

                IntPtr detailBuffer = Marshal.AllocHGlobal(requiredSize);
                try
                {
                    Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(hDevInfo, ref interfaceData, detailBuffer, requiredSize, ref requiredSize, IntPtr.Zero))
                    {
                        IntPtr pPath = new(detailBuffer.ToInt64() + 4);
                        string? devicePath = Marshal.PtrToStringAuto(pPath);
                        if (devicePath == null || !devicePath.Contains("vid_2516", StringComparison.OrdinalIgnoreCase)) continue;

                        using var handle = CreateFile(
                            devicePath,
                            GENERIC_READ | GENERIC_WRITE,
                            FILE_SHARE_READ | FILE_SHARE_WRITE,
                            IntPtr.Zero,
                            OPEN_EXISTING,
                            FILE_FLAG_OVERLAPPED,
                            IntPtr.Zero);

                        if (handle.IsInvalid) continue;

                        HIDD_ATTRIBUTES attr = new() { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                        if (!HidD_GetAttributes(handle, ref attr) || attr.VendorID != 0x2516) continue;

                        StringBuilder sb = new(256);
                        string devSerial = HidD_GetSerialNumberString(handle, sb, 256) ? sb.ToString().Trim() : string.Empty;

                        string key = $"{attr.ProductID}_{devSerial}";
                        if (!seenSerials.Add(key)) continue;

                        var info = new DeviceInfo
                        {
                            VendorId = 0x2516,
                            ProductId = attr.ProductID,
                            SerialNumber = devSerial
                        };

                        switch (attr.ProductID)
                        {
                            case 0x01FE:
                                info.ModuleType = MasterHubModuleType.KeyDeck15;
                                info.Name = "MasterHub Key Deck (15 LCD keys)";
                                break;
                            case 0x0200:
                                info.ModuleType = MasterHubModuleType.Fader5;
                                info.Name = "MasterHub Fader (5 faders)";
                                break;
                            case 0x0204:
                                info.ModuleType = MasterHubModuleType.RollerDial;
                                info.Name = "MasterHub Roller (2 rollers)";
                                break;
                            case 0x01F6:
                                info.ModuleType = MasterHubModuleType.BaseStation;
                                info.Name = "MasterHub Base (base station)";
                                break;
                            case 0x0202:
                                info.ModuleType = MasterHubModuleType.Knob3;
                                info.Name = "MasterHub 3 Knobs (3 encoder knobs)";
                                break;
                            case 0x0206:
                                info.ModuleType = MasterHubModuleType.DialDisplay;
                                info.Name = "MasterHub Dial (knob with a 240x240 IPS screen)";
                                break;
                            case 0x131E:
                            case 0x1312:
                                info.ModuleType = MasterHubModuleType.ScreenDisplay;
                                info.Name = "MasterHub Display (IPS screen)";
                                break;
                            default:
                                info.ModuleType = MasterHubModuleType.Unknown;
                                info.Name = $"MasterHub device (PID 0x{attr.ProductID:X4})";
                                break;
                        }

                        list.Add(info);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDevInfo);
        }

        return list;
    }

    /// <summary>
    /// Awaryjne/natychmiastowe wygaszenie wszystkich podłączonych modułów MasterHub
    /// (wypełnienie ekranów czernią, minimalne podświetlenie, wygaszenie diod LED).
    /// Zwraca true jeśli wszystkie wykryte urządzenia zostały pomyślnie otwarte i wygaszone.
    /// </summary>
    public static bool ExtinguishAllConnectedDevices()
    {
        var devices = ScanDevices();
        if (devices.Count == 0) return true;

        bool allSucceeded = true;
        foreach (var dev in devices)
        {
            try
            {
                using var handle = ConnectDevice(dev.VendorId, dev.ProductId, dev.SerialNumber);
                if (handle == null || !handle.IsValid)
                {
                    allSucceeded = false;
                    continue;
                }

                switch (dev.ModuleType)
                {
                    case MasterHubModuleType.KeyDeck15:
                        handle.SetSwMode(true);
                        handle.FillScreen(0, 0, 0);
                        handle.AdjustBacklight(1);
                        break;

                    case MasterHubModuleType.BaseStation:
                        handle.AdjustLedBrightness(0, 0, 0);
                        handle.AdjustLedBrightness(0, 0xFF, 0);
                        handle.AdjustLedMode(0, 0, 0, false);
                        handle.AdjustLedColor(0, 0, 0, 0, 0, false);
                        handle.AdjustLedColor(0, 0xFF, 0, 0, 0, false);
                        break;

                    case MasterHubModuleType.Fader5:
                        handle.AdjustLedBrightness(1, 0, 0);
                        handle.AdjustLedBrightness(1, 0xFF, 0);
                        handle.AdjustLedBrightness(0, 0xFF, 0);
                        handle.AdjustLedMode(1, 0xFF, 0, false);
                        handle.AdjustLedColor(1, 0xFF, 0, 0, 0, false);
                        for (byte s = 0; s < 5; s++)
                        {
                            handle.AdjustLedBrightness(1, s, 0);
                            handle.AdjustLedColor(1, s, 0, 0, 0, false);
                        }
                        break;

                    case MasterHubModuleType.RollerDial:
                        handle.AdjustLedBrightness(2, 0, 0);
                        handle.AdjustLedBrightness(2, 0xFF, 0);
                        handle.AdjustLedBrightness(0, 0xFF, 0);
                        handle.AdjustLedMode(2, 0xFF, 0, false);
                        handle.AdjustLedColor(2, 0xFF, 0, 0, 0, false);
                        for (byte r = 0; r < 2; r++)
                        {
                            handle.AdjustLedBrightness(2, r, 0);
                            handle.AdjustLedColor(2, r, 0, 0, 0, false);
                        }
                        break;

                    case MasterHubModuleType.Knob3:
                        handle.SetKnobLedBrightness(0xFF, 0);
                        break;

                    case MasterHubModuleType.DialDisplay:
                        handle.SetDialSwMode(true);
                        handle.FillDialColor(0, 0, 0);
                        handle.AdjustDialBacklight(1);
                        break;
                }
            }
            catch
            {
                allSucceeded = false;
            }
        }
        return allSucceeded;
    }
}
