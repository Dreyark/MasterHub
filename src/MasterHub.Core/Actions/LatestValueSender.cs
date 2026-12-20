using System;
using System.Threading.Tasks;

namespace MasterHub.Core.Actions;

/// <summary>
/// Sends a value that changes faster than the receiver answers (a fader that is being moved): one send at a time, always the
/// newest value, and the last one is never lost. After a failure it waits a while, so a program that is not running is not
/// asked dozens of times a second.
/// </summary>
public sealed class LatestValueSender<T>
{
    private readonly Func<T, Task<bool>> _send;
    private readonly TimeSpan _spacing;
    private readonly TimeSpan _afterFailure;
    private readonly object _lock = new();
    private T _next = default!;
    private bool _hasNext;
    private bool _running;

    public LatestValueSender(Func<T, Task<bool>> send, TimeSpan spacing, TimeSpan afterFailure)
    {
        _send = send;
        _spacing = spacing;
        _afterFailure = afterFailure;
    }

    public void Post(T value)
    {
        lock (_lock)
        {
            _next = value;
            _hasNext = true;
            if (_running) return;
            _running = true;
        }
        _ = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        while (true)
        {
            T value;
            lock (_lock)
            {
                if (!_hasNext)
                {
                    _running = false;
                    return;
                }
                value = _next;
                _hasNext = false;
            }

            bool sent = false;
            try { sent = await _send(value).ConfigureAwait(false); }
            catch (Exception swallowed) { AppLog.Ignored(swallowed); }

            await Task.Delay(sent ? _spacing : _afterFailure).ConfigureAwait(false);
        }
    }
}
