using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NAudio.CoreAudioApi;

namespace MasterHub.Core.Audio;

/// <summary>
/// Controls Windows Master Volume, Microphone input levels, and per-process audio sessions using WASAPI / CoreAudio.
/// </summary>
public class WindowsAudioService : IAudioService, IDisposable
{
    private readonly MMDeviceEnumerator _deviceEnumerator = new();
    private bool _disposed;

    public float GetMasterPlaybackVolume()
    {
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return dev.AudioEndpointVolume.MasterVolumeLevelScalar;
        }
        catch
        {
            return 0f;
        }
    }

    public void SetMasterPlaybackVolume(float volume)
    {
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            dev.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    public bool ToggleMasterPlaybackMute()
    {
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            bool newMute = !dev.AudioEndpointVolume.Mute;
            dev.AudioEndpointVolume.Mute = newMute;
            return newMute;
        }
        catch
        {
            return false;
        }
    }

    public bool IsMasterPlaybackMuted()
    {
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return dev.AudioEndpointVolume.Mute;
        }
        catch
        {
            return false;
        }
    }

    public float GetMasterRecordingVolume()
    {
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            return dev.AudioEndpointVolume.MasterVolumeLevelScalar;
        }
        catch
        {
            return 0f;
        }
    }

    public void SetMasterRecordingVolume(float volume)
    {
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            dev.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    public bool ToggleMasterRecordingMute()
    {
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            bool newMute = !dev.AudioEndpointVolume.Mute;
            dev.AudioEndpointVolume.Mute = newMute;
            return newMute;
        }
        catch
        {
            return false;
        }
    }

    public bool IsMasterRecordingMuted()
    {
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            return dev.AudioEndpointVolume.Mute;
        }
        catch
        {
            return false;
        }
    }

    public List<AudioSessionItem> GetActiveAudioSessions()
    {
        var list = new List<AudioSessionItem>();

        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessionManager = dev.AudioSessionManager;
            sessionManager.RefreshSessions();
            var sessions = sessionManager.Sessions;

            for (int i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                int pid = (int)s.GetProcessID;
                if (pid <= 0) continue;

                string procName = "";
                string dispName = s.DisplayName;

                try
                {
                    using var proc = Process.GetProcessById(pid);
                    procName = proc.ProcessName;
                    if (string.IsNullOrWhiteSpace(dispName))
                    {
                        dispName = proc.MainWindowTitle;
                    }
                }
                catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

                if (string.IsNullOrWhiteSpace(procName)) continue;

                list.Add(new AudioSessionItem
                {
                    ProcessId = pid,
                    ProcessName = procName,
                    DisplayName = string.IsNullOrWhiteSpace(dispName) ? procName : dispName,
                    Volume = s.SimpleAudioVolume.Volume,
                    IsMuted = s.SimpleAudioVolume.Mute
                });
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        return list
            .GroupBy(x => x.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(x => x.DisplayName)
            .ToList();
    }

    private bool _micReadFailed;

    /// <summary>The programs with an active session on the default capture device: the ones that are recording the microphone.</summary>
    public IReadOnlyList<string> GetMicrophoneUsers()
    {
        var names = new List<string>();
        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            dev.AudioSessionManager.RefreshSessions();   // a call that started a moment ago is not in the cached list
            var sessions = dev.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                int pid = (int)s.GetProcessID;
                if (pid <= 0 || pid == Environment.ProcessId || s.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive) continue;
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    names.Add(proc.ProcessName);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { /* the program ended meanwhile */ }
            }
            _micReadFailed = false;   // readable again: a later failure is worth one new log line
        }
        catch (Exception ex)
        {
            if (!_micReadFailed) Diagnostics.AppLog.Write($"[Calls] microphone sessions not read: {ex.GetType().Name}");   // once, not every poll
            _micReadFailed = true;
        }
        return names;
    }

    // A fader move asks for the name behind every session many times a second; the answer is kept for a moment.
    private readonly ProcessNameCache _processNames = new();

    private bool IsProcess(int pid, string processName)
        => string.Equals(_processNames.Get(pid), processName, StringComparison.OrdinalIgnoreCase);

    public void SetProcessVolume(string processName, float volume)
    {
        if (string.IsNullOrWhiteSpace(processName)) return;

        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessionManager = dev.AudioSessionManager;
            sessionManager.RefreshSessions();
            var sessions = sessionManager.Sessions;

            for (int i = 0; i < sessions.Count; i++)
            {
                using var s = sessions[i];
                int pid = (int)s.GetProcessID;
                if (pid <= 0) continue;

                if (!IsProcess(pid, processName)) continue;
                try { s.SimpleAudioVolume.Volume = Math.Clamp(volume, 0f, 1f); }
                catch (System.Runtime.InteropServices.COMException) { /* the session ended meanwhile */ }
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    public bool ToggleProcessMute(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

        try
        {
            bool anyMatched = false;
            bool newMuteState = false;
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessionManager = dev.AudioSessionManager;
            sessionManager.RefreshSessions();
            var sessions = sessionManager.Sessions;

            for (int i = 0; i < sessions.Count; i++)
            {
                using var s = sessions[i];
                int pid = (int)s.GetProcessID;
                if (pid <= 0) continue;

                if (!IsProcess(pid, processName)) continue;
                try
                {
                    // Aplikacje wieloprocesowe/wielosesyjne (np. przeglądarki) mają kilka sesji audio.
                    // Nowy stan wyznacza pierwsza sesja, a następnie jest stosowany do WSZYSTKICH sesji procesu
                    // (wcześniej wyciszana była tylko pierwsza, więc dźwięk z pozostałych nadal grał).
                    if (!anyMatched)
                    {
                        newMuteState = !s.SimpleAudioVolume.Mute;
                        anyMatched = true;
                    }
                    s.SimpleAudioVolume.Mute = newMuteState;
                }
                catch (System.Runtime.InteropServices.COMException) { /* the session ended meanwhile */ }
            }

            return anyMatched && newMuteState;
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        return false;
    }

    public bool IsProcessMuted(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;

        try
        {
            using var dev = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessionManager = dev.AudioSessionManager;
            sessionManager.RefreshSessions();
            var sessions = sessionManager.Sessions;

            for (int i = 0; i < sessions.Count; i++)
            {
                using var s = sessions[i];
                int pid = (int)s.GetProcessID;
                if (pid <= 0) continue;

                if (!IsProcess(pid, processName)) continue;
                try { return s.SimpleAudioVolume.Mute; }
                catch (System.Runtime.InteropServices.COMException) { /* the session ended meanwhile */ }
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _deviceEnumerator.Dispose();
    }
}
