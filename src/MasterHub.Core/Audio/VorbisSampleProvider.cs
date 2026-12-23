using System;
using NAudio.Wave;
using NVorbis;

namespace MasterHub.Core.Audio;

/// <summary>An Ogg Vorbis file for the sound board: Media Foundation has no decoder for it on every Windows, so NVorbis reads it.</summary>
internal sealed class VorbisSampleProvider : ISampleProvider, IDisposable
{
    private readonly VorbisReader _reader;

    public VorbisSampleProvider(string file)
    {
        _reader = new VorbisReader(file);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(_reader.SampleRate, _reader.Channels);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(Span<float> buffer) => _reader.ReadSamples(buffer);

    public void Dispose() => _reader.Dispose();
}
