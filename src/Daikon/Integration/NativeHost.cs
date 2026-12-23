using System.Diagnostics;
using Daikon.Core;

namespace Daikon.Integration;

/// <summary>
/// The process a browser starts for the extension: reads one message, hands it to the running Daikon
/// (starting it if needed), answers and ends.
/// </summary>
public static class NativeHost
{
    private sealed record Reply(bool Ok, string? Error = null);

    public static int Run()
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        Reply reply;
        try
        {
            var capture = FramedJson.ReadAsync<CaptureRequest>(input).GetAwaiter().GetResult();
            reply = capture is null ? new(false, "Empty message") : Forward(capture);
        }
        catch (Exception e)
        {
            Log.Error("Browser message", e);
            reply = new(false, "Daikon could not read the message.");
        }

        FramedJson.WriteAsync(output, reply).GetAwaiter().GetResult();
        return reply.Ok ? 0 : 1;
    }

    private static Reply Forward(CaptureRequest capture)
    {
        // A web page has no business naming local files.
        if (capture.Kind == ReminderKind.File)
        {
            return new(false, "Not supported");
        }

        if (!Mutex.TryOpenExisting(@"Local\" + AppPaths.InstanceName, out var running))
        {
            Process.Start(new ProcessStartInfo(AppPaths.Exe, "--background") { UseShellExecute = true })?.Dispose();
        }

        running?.Dispose();
        return InstancePipe.TrySend(new(AppCommand.Capture, capture), TimeSpan.FromSeconds(15))
            ? new(true)
            : new(false, "Daikon is not running.");
    }
}
