using System.Text.Json;

namespace Daikon.Core;

public sealed record AppSettings
{
    public bool RunAtStartup { get; init; } = true;

    /// <summary>Offer the floating button after a right-click on selected text, a picture or a file.</summary>
    public bool ButtonOnRightClick { get; init; } = true;

    /// <summary>Offer the floating button as soon as text is highlighted.</summary>
    public bool ButtonOnHighlight { get; init; }

    /// <summary>Turned off by people who use the browser extension instead.</summary>
    public bool ButtonInBrowsers { get; init; } = true;

    public bool FileMenu { get; init; } = true;
    public bool HotkeyEnabled { get; init; } = true;
    public string Hotkey { get; init; } = "Ctrl+Alt+R";

    /// <summary>The tray icon was moved next to the clock once; after that its place is the user's choice.</summary>
    public bool TrayIconPromoted { get; init; }

    public bool WelcomeShown { get; init; }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;

    public SettingsStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "settings.json");
        Current = Load();
    }

    public event Action? Changed;

    public AppSettings Current { get; private set; }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        var next = change(Current);
        if (next == Current)
        {
            return;
        }

        AtomicFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(next, Json));
        Current = next;
        Changed?.Invoke();
    }

    private AppSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllBytes(_path)) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return new();
        }
    }
}
