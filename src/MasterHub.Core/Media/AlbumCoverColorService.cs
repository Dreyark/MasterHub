using System;
using System.Threading;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Media;

/// <summary>The main colour of the cover of what is played right now (T-23). It costs nothing while <see cref="IsEnabled"/> is off.</summary>
public interface IAlbumCoverColorService : IDisposable
{
    bool IsEnabled { get; set; }

    /// <summary><c>null</c>: nothing is played, there is no cover, or the cover is grey.</summary>
    SKColor? Color { get; }

    /// <summary>Can come from any thread.</summary>
    event Action? Changed;
}

/// <summary>Where the cover comes from. Used from one thread at a time.</summary>
internal interface ICoverSource : IDisposable
{
    /// <summary>A name for what is played, different for every track; <c>null</c> when nothing is.</summary>
    string? CurrentTrack();

    /// <summary>The picture of what <see cref="CurrentTrack"/> found, or <c>null</c>.</summary>
    byte[]? ReadCover();
}

/// <inheritdoc cref="IAlbumCoverColorService"/>
public sealed class AlbumCoverColorService : IAlbumCoverColorService
{
    private const int IntervalMs = 2000;

    /// <summary>Players name the new track first and hand over its cover a moment later, so the cover is read this many times.</summary>
    internal const int Reads = 3;

    private readonly Func<ICoverSource> _open;
    private readonly bool _useTimer;
    private readonly object _lock = new();
    private ICoverSource? _source;
    private Timer? _timer;
    private string? _track;
    private int _readsLeft;
    private bool _found;
    private bool _isEnabled;
    private bool _disposed;
    private bool _failed;

    /// <summary>Boxed, so that it is read in one piece from any thread.</summary>
    private volatile object? _color;

    public AlbumCoverColorService() : this(() => new WindowsMediaCover(), useTimer: true) { }

    internal AlbumCoverColorService(Func<ICoverSource> open, bool useTimer)
    {
        _open = open;
        _useTimer = useTimer;
    }

    public SKColor? Color => _color as SKColor?;

    public event Action? Changed;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value || _disposed) return;
            _isEnabled = value;
            if (!_useTimer) { if (!value) lock (_lock) Close(); return; }

            // the player is asked on the timer's thread only: opening and closing never hold up the window
            _timer ??= new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(0, value ? IntervalMs : Timeout.Infinite);
        }
    }

    /// <summary>Looks once at what is played.</summary>
    internal void Tick()
    {
        if (!_isEnabled) Monitor.Enter(_lock);        // the last one, which closes the source, must not be left out
        else if (!Monitor.TryEnter(_lock)) return;    // the look before is still waiting for the player
        bool changed = false;
        try
        {
            if (!_isEnabled || _disposed) { Close(); return; }
            _source ??= _open();
            changed = Look(_source);
        }
        catch (Exception ex)
        {
            if (!_failed) Diagnostics.AppLog.Write($"[Cover] the player of Windows was not read: {ex.GetType().Name} 0x{ex.HResult:X8}");
            _failed = true;   // said once, tried again
            Close();
            changed = SetColor(null);
        }
        finally { Monitor.Exit(_lock); }

        if (changed) Changed?.Invoke();
    }

    private bool Look(ICoverSource source)
    {
        string? track = source.CurrentTrack();
        if (track != _track)
        {
            _track = track;
            _readsLeft = track == null ? 0 : Reads;
            _found = false;
        }

        if (track == null) return SetColor(null);
        if (_readsLeft == 0) return false;

        _readsLeft--;
        var picture = source.ReadCover();
        if (picture != null)
        {
            _found = true;
            return SetColor(CoverColor.Of(picture));
        }

        // the colour of the track before stays until it is sure that this one has no cover
        return _readsLeft == 0 && !_found && SetColor(null);
    }

    private bool SetColor(SKColor? color)
    {
        if (Color == color) return false;
        _color = color;
        return true;
    }

    // call with the lock held
    private void Close()
    {
        _source?.Dispose();
        _source = null;
        _track = null;
        _readsLeft = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        if (!Monitor.TryEnter(_lock, 500)) return;   // a player that hangs must not keep the app from closing
        try { Close(); }
        finally { Monitor.Exit(_lock); }
    }
}
