using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MasterHub.Core.Overlay;

/// <summary>
/// The layers above the profile's own dial picture (T-19): a persistent status, a short notification, the value a control just set and a
/// question that the keys answer. It only keeps the state; whoever draws the deck reads <see cref="Current"/> after <see cref="Changed"/>.
/// </summary>
public interface IDeckOverlayService : IDisposable
{
    /// <summary>The strongest layer that is active, or <c>null</c>.</summary>
    OverlayContent? Current { get; }

    /// <summary>The colour the base's edge should breathe in (a question or a notification), or <c>null</c>.</summary>
    string? EdgeColorHex { get; }

    /// <summary>Raised after <see cref="Current"/> changed; may come from any thread.</summary>
    event Action? Changed;

    void ShowValue(string caption, int percent);

    /// <summary>A short note on the dial that needs no answer and lights nothing (the mode a turn control is now in).</summary>
    void ShowCaption(string title, string text);
    void Notify(string title, string text, string? colorHex, TimeSpan duration);
    void SetStatus(string title, string text, string? colorHex);
    void ClearStatus();

    /// <summary>Takes off the message on top (a notification, else the status): how it is closed on the keys of a deck without a dial.</summary>
    bool DismissMessage();

    /// <summary>Puts a question on the deck; returns its id, or <c>null</c> when another one is still open.</summary>
    string? Ask(string question, IReadOnlyList<string> answers, string? colorHex, TimeSpan timeout);

    DeckQuestion? GetQuestion(string id);

    /// <summary>A key was pressed while a question is open. <c>false</c> when the key is not an answer (or it came too soon).</summary>
    bool AnswerWithKey(int keyIndex);

    /// <summary>Closes the open question without an answer (a press of the dial).</summary>
    bool Dismiss();
}

/// <inheritdoc cref="IDeckOverlayService"/>
public sealed class DeckOverlayService : IDeckOverlayService
{
    /// <summary>How long a value ring stays after the last change.</summary>
    public static readonly TimeSpan ValueDuration = TimeSpan.FromSeconds(1.5);

    /// <summary>A key pressed this soon after a question appeared was aimed at what the key showed before, so it answers nothing.</summary>
    public static readonly TimeSpan AnswerGuard = TimeSpan.FromMilliseconds(400);

    private const int RememberedQuestions = 20;
    private const string QuestionColor = "#FF8C00";
    private const string NotificationColor = "#FF8C00";

    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private readonly ITimer _timer;
    private readonly Dictionary<string, DeckQuestion> _finished = new();
    private readonly Queue<string> _finishedOrder = new();

    private OverlayContent? _status;
    private OverlayContent? _notification;
    private OverlayContent? _value;
    private OverlayContent? _question;
    private DateTimeOffset _notificationUntil, _valueUntil, _questionUntil, _askedAt;
    private bool _disposed;

    public DeckOverlayService(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _timer = _time.CreateTimer(_ => Expire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public event Action? Changed;

    public OverlayContent? Current
    {
        get { lock (_lock) { return Top(); } }
    }

    public string? EdgeColorHex
    {
        get { lock (_lock) { return _question?.ColorHex ?? _notification?.ColorHex; } }
    }

    private OverlayContent? Top() => _question ?? _value ?? _notification ?? _status;

    public void ShowValue(string caption, int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        Change(() =>
        {
            var next = new OverlayContent(OverlayKind.Value, caption ?? "", clamped + "%", Percent: clamped);
            if (next != _value) _value = next;
            _valueUntil = _time.GetUtcNow() + ValueDuration;
        });
    }

    public void ShowCaption(string title, string text) => Change(() =>
    {
        _value = new OverlayContent(OverlayKind.Value, title ?? "", text ?? "");
        _valueUntil = _time.GetUtcNow() + ValueDuration;
    });

    public void Notify(string title, string text, string? colorHex, TimeSpan duration) => Change(() =>
    {
        _notification = new OverlayContent(OverlayKind.Notification, title ?? "", text ?? "", colorHex ?? NotificationColor);
        _notificationUntil = _time.GetUtcNow() + duration;
    });

    public void SetStatus(string title, string text, string? colorHex) =>
        Change(() => _status = new OverlayContent(OverlayKind.Status, title ?? "", text ?? "", colorHex));

    public void ClearStatus() => Change(() => _status = null);

    public bool DismissMessage()
    {
        bool dismissed = false;
        Change(() =>
        {
            dismissed = _notification != null || _status != null;
            if (_notification != null) _notification = null;
            else _status = null;
        });
        return dismissed;
    }

    public string? Ask(string question, IReadOnlyList<string> answers, string? colorHex, TimeSpan timeout)
    {
        if (answers == null || answers.Count is < 1 or > QuestionLayout.MaxAnswers) return null;

        string? id = null;
        Change(() =>
        {
            if (_question != null) return;
            id = Guid.NewGuid().ToString("N")[..12];
            _question = new OverlayContent(OverlayKind.Question, "", question ?? "", colorHex ?? QuestionColor, Answers: answers.ToArray(), QuestionId: id);
            _askedAt = _time.GetUtcNow();
            _questionUntil = _askedAt + timeout;
        });
        return id;
    }

    public DeckQuestion? GetQuestion(string id)
    {
        Expire();   // the answer must not depend on how punctual the timer is
        lock (_lock)
        {
            if (_question?.QuestionId == id) return new DeckQuestion(id!, QuestionState.Pending);
            return id != null && _finished.TryGetValue(id, out var done) ? done : null;
        }
    }

    public bool AnswerWithKey(int keyIndex)
    {
        bool answered = false;
        Change(() =>
        {
            if (_question?.Answers is not { } answers || _time.GetUtcNow() - _askedAt < AnswerGuard) return;

            int index = QuestionLayout.KeysFor(answers.Count).ToList().IndexOf(keyIndex);
            if (index < 0) return;

            Finish(new DeckQuestion(_question.QuestionId!, QuestionState.Answered, answers[index], index));
            answered = true;
        });
        return answered;
    }

    public bool Dismiss()
    {
        bool dismissed = false;
        Change(() =>
        {
            if (_question == null) return;
            Finish(new DeckQuestion(_question.QuestionId!, QuestionState.Dismissed));
            dismissed = true;
        });
        return dismissed;
    }

    private void Finish(DeckQuestion result)
    {
        _finished[result.Id] = result;
        _finishedOrder.Enqueue(result.Id);
        while (_finishedOrder.Count > RememberedQuestions) _finished.Remove(_finishedOrder.Dequeue());
        _question = null;
    }

    private void Expire() => Change(() =>
    {
        var now = _time.GetUtcNow();
        if (_value != null && now >= _valueUntil) _value = null;
        if (_notification != null && now >= _notificationUntil) _notification = null;
        if (_question != null && now >= _questionUntil) Finish(new DeckQuestion(_question.QuestionId!, QuestionState.TimedOut));
    });

    /// <summary>Applies a change, sets the timer to the next deadline and tells the listeners when what is on top (or the edge) differs.</summary>
    private void Change(Action apply)
    {
        bool changed;
        lock (_lock)
        {
            if (_disposed) return;
            var before = (Top(), _question?.ColorHex ?? _notification?.ColorHex);
            apply();
            changed = before != (Top(), _question?.ColorHex ?? _notification?.ColorHex);
            Schedule();
        }

        if (changed) Changed?.Invoke();
    }

    private void Schedule()
    {
        DateTimeOffset? next = null;
        void Consider(bool active, DateTimeOffset until)
        {
            if (active && (next == null || until < next)) next = until;
        }

        Consider(_value != null, _valueUntil);
        Consider(_notification != null, _notificationUntil);
        Consider(_question != null, _questionUntil);

        var due = next is { } at ? at - _time.GetUtcNow() : Timeout.InfiniteTimeSpan;
        if (next != null && due < TimeSpan.Zero) due = TimeSpan.Zero;
        _timer.Change(due, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _timer.Dispose();
        }
    }
}
