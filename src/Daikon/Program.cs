using Daikon.Core;
using Daikon.Integration;

namespace Daikon;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Browsers start a native messaging host with the calling extension's origin as an argument.
        if (args.Any(a => a.StartsWith("chrome-extension://", StringComparison.Ordinal)))
        {
            return NativeHost.Run();
        }

        if (args.Contains("--unregister"))
        {
            WindowsIntegration.RemoveAll();
            Notifier.Uninstall();
            return 0;
        }

        var message = ParseCommand(args);
        using var mutex = new Mutex(initiallyOwned: true, @"Local\" + AppPaths.InstanceName, out var isFirst);
        if (!isFirst)
        {
            return message is null || InstancePipe.TrySend(message, TimeSpan.FromSeconds(10)) ? 0 : 1;
        }

        if (message?.Command == AppCommand.Quit)
        {
            return 0;
        }

        var app = new App(message);
        app.InitializeComponent();
        var exit = app.Run();
        mutex.ReleaseMutex();
        return exit;
    }

    /// <summary>Null means: run in the background without showing anything.</summary>
    private static AppMessage? ParseCommand(string[] args)
    {
        if (args.Length == 0)
        {
            return new(AppCommand.ShowWindow);
        }

        switch (args[0])
        {
            case "--new":
                return new(AppCommand.NewReminder);
            case "--quit":
                return new(AppCommand.Quit);
            case "--file" when args.Length > 1:
                return new(
                    AppCommand.Capture,
                    new CaptureRequest { Kind = ReminderKind.File, Files = args.Skip(1).Select(Path.GetFullPath).ToArray() });
            default:
                // Includes --background (sign-in) and -ToastActivated (a click on an old notification).
                return null;
        }
    }
}
