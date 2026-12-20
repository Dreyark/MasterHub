using MasterHub.Core.Actions;

namespace MasterHub.Tests;

/// <summary>A moving fader: one send at a time, the last value always arrives, and a failure is not repeated at once.</summary>
public sealed class LatestValueSenderTests
{
    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public async Task WhileOneIsSent_OnlyTheNewestWaits()
    {
        var sent = new List<int>();
        var answer = new TaskCompletionSource();
        var sender = new LatestValueSender<int>(async v => { lock (sent) sent.Add(v); await answer.Task; return true; }, TimeSpan.Zero, TimeSpan.Zero);

        sender.Post(1);
        await Until(() => { lock (sent) return sent.Count == 1; });
        for (int v = 2; v <= 50; v++) sender.Post(v);
        answer.SetResult();

        await Until(() => { lock (sent) return sent.Count == 2; });
        Assert.Equal(new[] { 1, 50 }, sent);

        sender.Post(51);   // it starts again after it went quiet
        await Until(() => { lock (sent) return sent[^1] == 51; });
    }

    [Fact]
    public async Task AfterAFailure_ItWaits_AndThenSendsTheLastValue()
    {
        var sent = new List<(int Value, DateTime At)>();
        var sender = new LatestValueSender<int>(v =>
        {
            lock (sent) sent.Add((v, DateTime.UtcNow));
            return v == 1 ? throw new InvalidOperationException("not running") : Task.FromResult(true);
        }, TimeSpan.Zero, TimeSpan.FromMilliseconds(600));

        sender.Post(1);
        await Until(() => { lock (sent) return sent.Count == 1; });
        sender.Post(2);
        sender.Post(3);

        await Until(() => { lock (sent) return sent.Count == 2; });
        Assert.Equal(3, sent[1].Value);
        Assert.True(sent[1].At - sent[0].At >= TimeSpan.FromMilliseconds(550));
    }
}
