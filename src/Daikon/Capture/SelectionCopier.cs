using System.Runtime.InteropServices;
using System.Windows;
using Daikon.Core;

namespace Daikon.Capture;

/// <summary>
/// Hotkey fallback for apps that do not expose their selection: presses Ctrl+C for the user, reads the
/// result and puts the old clipboard back. Runs on the UI thread, which the clipboard requires.
/// </summary>
internal static class SelectionCopier
{
    private const ushort VkControl = 0x11;
    private static readonly int[] Modifiers = [0x10, VkControl, 0x12, 0x5B, 0x5C];

    public static async Task<CaptureRequest?> CopyAsync(IntPtr window)
    {
        // In a terminal, Ctrl+C stops the running program.
        if (Native.ClassName(window) is "ConsoleWindowClass" or "CASCADIA_HOSTING_WINDOW_CLASS" or "mintty" or "PuTTY"
            || Native.GetForegroundWindow() != window)
        {
            return null;
        }

        // The hotkey's own keys are still down; wait, or the app sees Ctrl+Alt+C.
        for (var i = 0; Modifiers.Any(k => Native.GetAsyncKeyState(k) < 0); i++)
        {
            if (i == 60)
            {
                return null;
            }

            await Task.Delay(25);
        }

        var saved = Snapshot();
        var before = Native.GetClipboardSequenceNumber();
        PressCopy();
        for (var i = 0; i < 16 && Native.GetClipboardSequenceNumber() == before; i++)
        {
            await Task.Delay(25);
        }

        if (Native.GetClipboardSequenceNumber() == before)
        {
            return null; // Nothing was selected, so the clipboard is untouched.
        }

        await Task.Delay(40);
        var result = ClipboardReader.Read();
        Restore(saved);
        return result is null ? null : result with { SourceApp = SourceApp.Of(window).DisplayName };
    }

    private static void PressCopy()
    {
        const ushort c = 0x43;
        const uint keyUp = 2;
        Native.INPUT[] keys =
        [
            Key(VkControl, 0), Key(c, 0), Key(c, keyUp), Key(VkControl, keyUp),
        ];
        _ = Native.SendInput((uint)keys.Length, keys, Marshal.SizeOf<Native.INPUT>());

        static Native.INPUT Key(ushort key, uint flags) =>
            new() { Type = 1, Key = new Native.KEYBDINPUT { VirtualKey = key, Flags = flags } };
    }

    private static DataObject? Snapshot()
    {
        try
        {
            var current = Clipboard.GetDataObject();
            if (current is null)
            {
                return null;
            }

            var copy = new DataObject();
            foreach (var format in current.GetFormats(autoConvert: false))
            {
                try
                {
                    if (current.GetData(format, autoConvert: false) is { } data)
                    {
                        copy.SetData(format, data);
                    }
                }
                catch (Exception e) when (e is COMException or NotSupportedException or OutOfMemoryException)
                {
                    // Formats private to one app cannot always be copied; keep the rest.
                }
            }

            return copy;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static void Restore(DataObject? saved)
    {
        try
        {
            if (saved is null || saved.GetFormats().Length == 0)
            {
                Clipboard.Clear();
            }
            else
            {
                Clipboard.SetDataObject(saved, copy: true);
            }
        }
        catch (Exception e) when (e is COMException or NotSupportedException)
        {
            Log.Error("Restore clipboard", e);
        }
    }
}

internal static class ClipboardReader
{
    /// <summary>Files, a picture or text from the clipboard, in that order. Null if it holds none of them.</summary>
    public static CaptureRequest? Read()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                return new()
                {
                    Kind = ReminderKind.File,
                    Files = Clipboard.GetFileDropList().Cast<string>().ToArray(),
                };
            }

            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText().Trim();
                return text.Length == 0 ? null : new() { Kind = ReminderKind.Text, Text = text.Replace("\r\n", "\n") };
            }

            return Clipboard.GetImage() is { } image
                ? new() { Kind = ReminderKind.Image, Image = Images.ToPng(image) }
                : null;
        }
        catch (Exception e) when (e is COMException or ExternalException)
        {
            Log.Error("Read clipboard", e);
            return null;
        }
    }
}
