using System.Text.Json;
using System.Text.Json.Serialization;

namespace Daikon.Core;

/// <summary>Something the user chose "Remind me" on. Also the message format between Daikon processes.</summary>
public sealed record CaptureRequest
{
    public ReminderKind Kind { get; init; }
    public string? Text { get; init; }

    /// <summary>Base64 in JSON. Any format that Windows can decode.</summary>
    public byte[]? Image { get; init; }

    public IReadOnlyList<string> Files { get; init; } = [];
    public string? SourceApp { get; init; }
    public string? SourceUrl { get; init; }

    /// <summary>Suggested reminder name when the user leaves it empty.</summary>
    public string SuggestedTitle()
    {
        switch (Kind)
        {
            case ReminderKind.Text:
                return FirstLine(Text ?? "", 80);
            case ReminderKind.File when Files.Count > 0:
                var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Files[0]));
                name = name.Length == 0 ? Files[0] : name;
                return Files.Count == 1 ? name : $"{name} and {Files.Count - 1} more";
            case ReminderKind.Image:
                return SourceApp is null ? "Picture" : $"Picture from {SourceApp}";
            default:
                return "Reminder";
        }
    }

    public static string FirstLine(string text, int maxLength)
    {
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "Reminder";
        return line.Length <= maxLength ? line : line[..(maxLength - 1)].TrimEnd() + "…";
    }
}

/// <summary>What one Daikon process asks of the one that is already running.</summary>
public enum AppCommand
{
    ShowWindow,
    NewReminder,
    Capture,
    Quit,
}

public sealed record AppMessage(AppCommand Command, CaptureRequest? Capture = null)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}
