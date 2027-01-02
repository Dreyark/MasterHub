using Avalonia.Headless;
using Avalonia.Threading;

[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]
[assembly: AssemblyFixture(typeof(MasterHub.UiTests.WindowTestSession))]

namespace MasterHub.UiTests;

/// <summary>
/// One application and one dispatcher for all window tests, made before the first test runs.
/// By default every test gets a new dispatcher, and it belongs to the thread that asks for <see cref="Dispatcher.UIThread"/> first. Work that
/// an earlier test left in the background (a timer, a late answer) could be that thread, and the next test then failed with
/// "a different thread owns it".
/// </summary>
public sealed class WindowTestSession
{
    public WindowTestSession() => Dispatcher = Session.Dispatch(() => Dispatcher.UIThread, CancellationToken.None).GetAwaiter().GetResult();

    internal static HeadlessUnitTestSession Session => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(WindowTestSession).Assembly);

    internal Dispatcher Dispatcher { get; }
}

public sealed class WindowTestSessionTests(WindowTestSession windows)
{
    [Fact]
    public async Task BackgroundWork_BetweenTwoTests_FindsTheDispatcherOfTheWindows()
    {
        for (int test = 0; test < 3; test++)
        {
            Assert.Same(windows.Dispatcher, await Task.Run(() => Dispatcher.UIThread));
            Assert.True(await WindowTestSession.Session.Dispatch(() => Dispatcher.UIThread.CheckAccess(), CancellationToken.None));
        }
    }
}
