using System.Buffers.Binary;
using System.Text.Json;

namespace Daikon.Core;

/// <summary>
/// Length-prefixed JSON: a 4-byte little-endian size, then UTF-8. This is the browsers' native messaging
/// format, and Daikon uses it between its own processes too.
/// </summary>
public static class FramedJson
{
    public const int MaxBytes = 64 * 1024 * 1024;

    public static async Task WriteAsync<T>(Stream stream, T value, CancellationToken cancel = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(value, AppMessage.Json);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, cancel).ConfigureAwait(false);
        await stream.FlushAsync(cancel).ConfigureAwait(false);
    }

    /// <summary>Returns null when the message is "null"; throws if the stream ends or the size is not sane.</summary>
    public static async Task<T?> ReadAsync<T>(Stream stream, CancellationToken cancel = default)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, cancel).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxBytes)
        {
            throw new InvalidDataException($"Message size {length} is out of range.");
        }

        var body = new byte[length];
        await stream.ReadExactlyAsync(body, cancel).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(body, AppMessage.Json);
    }
}
