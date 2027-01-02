using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Profiles.Packages;

namespace MasterHub.Core.SystemControl;

/// <summary>
/// How a second start of the app hands the file it was given to the one that already runs: a named pipe that only the same Windows user
/// can open. The receiver accepts nothing but the path of an existing file of a type it opens (see <see cref="OpenRequest"/>).
/// </summary>
public sealed class OpenFileChannel : IDisposable
{
    private const int MaxBytes = 16 * 1024;

    private readonly CancellationTokenSource _stop = new();

    /// <summary>One channel per Windows session, like the single-instance lock.</summary>
    public static string DefaultName => $"MasterHub.OpenFile.{(TestCopy.IsOn ? "Test." : "")}{Process.GetCurrentProcess().SessionId}";

    private OpenFileChannel(string name, Action<string> open) => _ = Task.Run(() => ListenAsync(name, open, _stop.Token));

    public static OpenFileChannel Listen(string name, Action<string> open) => new(name, open);

    public void Dispose() => _stop.Cancel();

    /// <summary>Sends the path to the running instance. <c>false</c> when nobody took it.</summary>
    public static bool Send(string name, string path, TimeSpan timeout)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect((int)timeout.TotalMilliseconds);
            if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(-1);   // so the running window may come to the front
            byte[] bytes = Encoding.UTF8.GetBytes(path);
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task ListenAsync(string name, Action<string> open, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);

                // a sender that never closes its end must not hold the channel
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(3));
                var buffer = new byte[MaxBytes];
                int length = 0, read;
                while (length < MaxBytes && (read = await pipe.ReadAsync(buffer.AsMemory(length), limit.Token).ConfigureAwait(false)) > 0)
                    length += read;

                if (OpenRequest.PackagePath(new[] { Encoding.UTF8.GetString(buffer, 0, length) }) is { } path) open(path);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Diagnostics.AppLog.Write($"[OpenFile] {ex.GetType().Name}");
                try { await Task.Delay(TimeSpan.FromSeconds(5), stop).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
