using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Native;
using Microsoft.Win32.SafeHandles;

namespace MasterHub.Core.Devices.Virtual;

/// <summary>
/// A named pipe that stands in for the USB connection of one module: the driver gets an ordinary <see cref="MasterHubDeviceHandle"/> on one end,
/// so its reading, writing and safety guard run as they do on a real module.
/// </summary>
internal sealed class ModulePipe : IDisposable
{
    /// <summary>Length of the input reports of every module.</summary>
    private const int InputLength = 64;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    private readonly NamedPipeServerStream _server;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _writeLock = new();
    private int _disposed;

    public MasterHubDeviceHandle Handle { get; }

    /// <param name="written">Gets every output report of the driver, in order, on a thread of the pipe.</param>
    public ModulePipe(ushort productId, string serial, Action<byte[]> written)
    {
        string name = "MasterHub.Virtual." + Guid.NewGuid().ToString("N");
        _server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Message,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 1 << 16, 1 << 20);
        // opened the way the driver opens a module: File.OpenHandle would tie the handle to .NET's own completion port
        var client = CreateFile(@"\\.\pipe\" + name, 0xC0000000, 0, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (client.IsInvalid)
        {
            _server.Dispose();
            throw new IOException("The pipe of a virtual module did not open.");
        }
        _server.WaitForConnection();
        Handle = new MasterHubDeviceHandle(client, 0x2516, productId, serial, name);
        _ = Task.Run(() => ReadWritesAsync(written));
    }

    private async Task ReadWritesAsync(Action<byte[]> written)
    {
        var buffer = new byte[512];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                int length = await _server.ReadAsync(buffer, _stop.Token).ConfigureAwait(false);
                if (length == 0) return;   // the driver let go of the module
                written(buffer.AsSpan(0, length).ToArray());
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
    }

    /// <summary>The module reports something. <c>false</c> when the driver has let go of it.</summary>
    public bool Report(params byte[] report)
    {
        if (Volatile.Read(ref _disposed) != 0 || !Handle.IsValid) return false;
        var full = new byte[InputLength];
        report.CopyTo(full, 0);
        try
        {
            lock (_writeLock) _server.Write(full);
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        Handle.Dispose();
        _server.Dispose();
    }
}
