using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using MasterHub.Core.Profiles;
using MasterHub.Core.SystemControl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>An interface whose methods do nothing and are written down. A test can answer single ones.</summary>
public class Stub<T> : DispatchProxy where T : class
{
    private readonly Dictionary<string, Func<object?[], object?>> _answers = new();
    public List<(string Name, object?[] Args)> Calls { get; } = new();

    public static (T Service, Stub<T> Control) New()
    {
        T service = Create<T, Stub<T>>();
        return (service, (Stub<T>)(object)service);
    }

    public Stub<T> On(string method, Func<object?[], object?> answer)
    {
        _answers[method] = answer;
        return this;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        lock (Calls) Calls.Add((method!.Name, args ?? []));
        if (_answers.TryGetValue(method.Name, out var answer)) return answer(args ?? []);
        var type = method.ReturnType;
        if (type == typeof(void)) return null;
        if (type == typeof(Task)) return Task.CompletedTask;
        if (type == typeof(Task<bool>)) return Task.FromResult(false);
        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }
}

internal static class ClientTesting
{
    public static void Until(Func<bool> done, string what) => Assert.True(SpinWait.SpinUntil(done, 5000), what);

    /// <summary>Serves every web socket, whatever its address is.</summary>
    public static Task<MockServer> SocketServerAsync(Func<WebSocket, string, Task> serve) => MockServer.StartAsync(app => app.Run(async context =>
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        try { await serve(socket, context.Request.Path); }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException) { }
    }));

    public static Task SendTextAsync(WebSocket socket, string text) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>One message, or null when the other side is gone.</summary>
    public static async Task<string?> ReceiveTextAsync(WebSocket socket)
    {
        using var end = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var buffer = new byte[64 * 1024];
        int length = 0;
        WebSocketReceiveResult part;
        do
        {
            part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), end.Token);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            length += part.Count;
        } while (!part.EndOfMessage);
        return Encoding.UTF8.GetString(buffer, 0, length);
    }
}
