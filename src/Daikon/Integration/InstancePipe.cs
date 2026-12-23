using System.IO.Pipes;
using Daikon.Capture;
using Daikon.Core;

namespace Daikon.Integration;

/// <summary>Carries messages from short-lived Daikon processes to the one that is running.</summary>
public sealed class InstancePipe(Action<AppMessage> onMessage) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();

    public void Start() => _ = Task.Run(ListenAsync);

    public void Dispose() => _stop.Cancel();

    public static bool TrySend(AppMessage message, TimeSpan timeout)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(
                ".", AppPaths.InstanceName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect(timeout);

            // The user just clicked something in this process or its parent; pass on the right to take focus.
            if (Native.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server))
            {
                Native.AllowSetForegroundWindow(server);
            }

            using var limit = new CancellationTokenSource(timeout);
            FramedJson.WriteAsync(pipe, message, limit.Token).GetAwaiter().GetResult();
            return pipe.ReadAsync(new byte[1], limit.Token).AsTask().GetAwaiter().GetResult() == 1;
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            Log.Error("Could not reach the running Daikon", e);
            return false;
        }
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = new NamedPipeServerStream(
                    AppPaths.InstanceName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                Log.Error("Pipe listener", e);
                await Task.Delay(1000);
                continue;
            }

            // Listen again at once: selecting several files starts one process for each.
            _ = HandleAsync(pipe);
        }
    }

    private async Task HandleAsync(NamedPipeServerStream pipe)
    {
        try
        {
            await using (pipe)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(15));
                var message = await FramedJson.ReadAsync<AppMessage>(pipe, limit.Token);
                if (message is not null)
                {
                    onMessage(message);
                }

                await pipe.WriteAsync(new byte[] { 1 }, limit.Token);
                await pipe.FlushAsync(limit.Token);
            }
        }
        catch (Exception e)
        {
            Log.Error("Pipe message", e);
        }
    }
}
