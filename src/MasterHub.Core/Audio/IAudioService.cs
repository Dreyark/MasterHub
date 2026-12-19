using System;
using System.Collections.Generic;

namespace MasterHub.Core.Audio;

public interface IAudioService : IDisposable
{
    float GetMasterPlaybackVolume();
    void SetMasterPlaybackVolume(float volume);
    bool ToggleMasterPlaybackMute();
    bool IsMasterPlaybackMuted();

    float GetMasterRecordingVolume();
    void SetMasterRecordingVolume(float volume);
    bool ToggleMasterRecordingMute();
    bool IsMasterRecordingMuted();

    List<AudioSessionItem> GetActiveAudioSessions();
    void SetProcessVolume(string processName, float volume);
    bool ToggleProcessMute(string processName);
    bool IsProcessMuted(string processName);

    /// <summary>The programs that are recording the default microphone right now (T-18 call detection); empty when it cannot be read.</summary>
    IReadOnlyList<string> GetMicrophoneUsers() => Array.Empty<string>();
}
