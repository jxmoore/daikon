namespace Daikon;

/// <summary>Small local error log. It never holds reminder contents or captured text.</summary>
public static class Log
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();
    private static string FilePath => Path.Combine(AppPaths.Data, "daikon.log");

    public static void Error(string what, Exception e) => Write($"ERROR {what}: {e}");

    public static void Info(string message) => Write($"INFO  {message}");

    private static void Write(string line)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Data);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                {
                    file.MoveTo(FilePath + ".old", overwrite: true);
                }

                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Logging must never be the thing that breaks the app.
            }
        }
    }
}
