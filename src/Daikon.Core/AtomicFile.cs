namespace Daikon.Core;

/// <summary>Writes a file so that a crash or power loss leaves either the old or the new content.</summary>
public static class AtomicFile
{
    public static string BackupPath(string path) => path + ".bak";

    public static void Write(string path, byte[] content)
    {
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }

        // Virus scanners, search and backup tools open files for a moment, often right after a change.
        const int attempts = 10;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Swap(temp, path);
                return;
            }
            catch (Exception e) when (attempt < attempts && e is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(30);
            }
        }
    }

    private static void Swap(string temp, string path)
    {
        if (File.Exists(path))
        {
            File.Replace(temp, path, BackupPath(path), ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temp, path);
        }
    }
}
