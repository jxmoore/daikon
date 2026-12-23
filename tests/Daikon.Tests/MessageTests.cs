using System.Text;
using Daikon.Core;

namespace Daikon.Tests;

public class MessageTests
{
    [Fact]
    public async Task Capture_round_trips()
    {
        using var stream = new MemoryStream();
        var sent = new AppMessage(AppCommand.Capture, new CaptureRequest
        {
            Kind = ReminderKind.Image,
            Image = [1, 2, 3],
            SourceUrl = "https://example.com/",
        });
        await FramedJson.WriteAsync(stream, sent);
        stream.Position = 0;

        var received = await FramedJson.ReadAsync<AppMessage>(stream);
        Assert.Equal(AppCommand.Capture, received!.Command);
        Assert.Equal([1, 2, 3], received.Capture!.Image);
        Assert.Equal("https://example.com/", received.Capture.SourceUrl);
    }

    [Fact]
    public async Task Rejects_an_absurd_size()
    {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes("GET / HTTP/1.1"));
        await Assert.ThrowsAsync<InvalidDataException>(() => FramedJson.ReadAsync<AppMessage>(stream));
    }

    [Theory]
    [InlineData("\r\n  Call Dana  \nabout the lease", "Call Dana")]
    [InlineData("   ", "Reminder")]
    public void Suggests_the_first_line_of_text(string text, string expected) =>
        Assert.Equal(expected, new CaptureRequest { Kind = ReminderKind.Text, Text = text }.SuggestedTitle());

    [Fact]
    public void Suggests_file_names()
    {
        Assert.Equal("a.pdf", new CaptureRequest { Kind = ReminderKind.File, Files = [@"C:\x\a.pdf"] }.SuggestedTitle());
        Assert.Equal("x", new CaptureRequest { Kind = ReminderKind.File, Files = [@"C:\x\"] }.SuggestedTitle());
        Assert.Equal(@"C:\", new CaptureRequest { Kind = ReminderKind.File, Files = [@"C:\"] }.SuggestedTitle());
        Assert.Equal(
            "a.pdf and 2 more",
            new CaptureRequest { Kind = ReminderKind.File, Files = [@"C:\a.pdf", @"C:\b", @"C:\c"] }.SuggestedTitle());
    }
}
