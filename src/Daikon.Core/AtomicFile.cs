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
