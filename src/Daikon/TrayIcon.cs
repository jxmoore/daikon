using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Daikon.Core;
using H.NotifyIcon;
using Wpf.Ui.Controls;
using MenuItem = Wpf.Ui.Controls.MenuItem;

namespace Daikon;

public sealed class TrayIcon : IDisposable
{
    private readonly TaskbarIcon _icon;

    public TrayIcon(Action open, Action create, Action settings, Action quit)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Open Daikon", SymbolRegular.Alert24, open, FontWeights.SemiBold));
        menu.Items.Add(Item("New reminder", SymbolRegular.Add24, create));
        menu.Items.Add(Item("Settings", SymbolRegular.Settings24, settings));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Quit", SymbolRegular.Dismiss24, quit));

        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/daikon.ico")).Stream;
        _icon = new TaskbarIcon
        {
            Icon = new System.Drawing.Icon(stream, SystemInformationSize()),
            ToolTipText = "Daikon",
            ContextMenu = menu,
            DoubleClickCommand = new Command(open),
            NoLeftClickDelay = true,
        };
        _icon.ForceCreate(enablesEfficiencyMode: false); // Efficiency mode would throttle our timers.
    }

    public void Update(IReadOnlyList<Reminder> reminders)
    {
        var now = DateTime.Now;
        var open = reminders.Where(r => !r.IsCompleted).OrderBy(r => r.DueAt).ToList();
        var waiting = open.Count(r => r.DueAt <= now);
        var next = open.FirstOrDefault(r => r.DueAt > now);
        var lines = new List<string> { "Daikon" };
        if (waiting > 0)
        {
            lines.Add(waiting == 1 ? "1 reminder is waiting" : $"{waiting} reminders are waiting");
        }

        if (next is not null)
        {
            lines.Add($"Next: {CaptureRequest.FirstLine(next.Title, 50)}");
            lines.Add(When.Describe(next.DueAt.LocalDateTime, now));
        }

        _icon.ToolTipText = string.Join('\n', lines); // Windows shows at most 127 characters.
    }

    public void Dispose() => _icon.Dispose();

    private static System.Drawing.Size SystemInformationSize()
    {
        var side = (int)Math.Round(SystemParameters.SmallIconWidth * DpiScale());
        return new(side, side);
    }

    private static double DpiScale()
    {
        using var screen = System.Drawing.Graphics.FromHwnd(IntPtr.Zero);
        return screen.DpiX / 96;
    }

    private static MenuItem Item(string text, SymbolRegular symbol, Action action, FontWeight? weight = null)
    {
        var item = new MenuItem
        {
            Header = text,
            Icon = new SymbolIcon(symbol),
            FontWeight = weight ?? FontWeights.Normal,
        };
        item.Click += (_, _) => action();
        return item;
    }

    private sealed class Command(Action action) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => action();
    }
}
