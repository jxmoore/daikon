using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Daikon.Capture;

/// <summary>A key combination such as "Ctrl+Alt+R".</summary>
public sealed record KeyChord(ModifierKeys Modifiers, Key Key)
{
    private static readonly (ModifierKeys Modifier, string Name)[] Names =
    [
        (ModifierKeys.Control, "Ctrl"),
        (ModifierKeys.Alt, "Alt"),
        (ModifierKeys.Shift, "Shift"),
        (ModifierKeys.Windows, "Win"),
    ];

    public static KeyChord? Parse(string text)
    {
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = ModifierKeys.None;
        foreach (var part in parts[..^1])
        {
            var match = Names.FirstOrDefault(n => n.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (match.Name is null)
            {
                return null;
            }

            modifiers |= match.Modifier;
        }

        var name = parts[^1].Length == 1 && char.IsAsciiDigit(parts[^1][0]) ? "D" + parts[^1] : parts[^1];
        return Enum.TryParse<Key>(name, ignoreCase: true, out var key) && key != Key.None ? new(modifiers, key) : null;
    }

    public override string ToString()
    {
        var key = Key is >= Key.D0 and <= Key.D9 ? Key.ToString()[1..] : Key.ToString();
        return string.Join('+', Names.Where(n => Modifiers.HasFlag(n.Modifier)).Select(n => n.Name).Append(key));
    }
}

/// <summary>Registers one system-wide hotkey. Create and use it on the UI thread.</summary>
public sealed class Hotkey : IDisposable
{
    private const int Id = 1;
    private readonly HwndSource _source;
    private readonly Action _onPressed;

    public Hotkey(Action onPressed)
    {
        _onPressed = onPressed;
        _source = new HwndSource(new HwndSourceParameters("DaikonHotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _source.AddHook(OnMessage);
    }

    /// <summary>Replaces the current hotkey. Returns false if another app already uses the combination.</summary>
    public bool Set(KeyChord? chord)
    {
        Native.UnregisterHotKey(_source.Handle, Id);
        const uint noRepeat = 0x4000;
        return chord is null || Native.RegisterHotKey(
            _source.Handle, Id, (uint)chord.Modifiers | noRepeat, (uint)KeyInterop.VirtualKeyFromKey(chord.Key));
    }

    public void Dispose()
    {
        Native.UnregisterHotKey(_source.Handle, Id);
        _source.Dispose();
    }

    private IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == Native.WM_HOTKEY)
        {
            handled = true;
            _onPressed();
        }

        return IntPtr.Zero;
    }
}
