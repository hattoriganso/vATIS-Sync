using System.Text;

namespace VatisSync.Core;

/// <summary>How both logs put an entry on disk. Throws on failure; each log decides what to swallow.</summary>
internal static class LogFile
{
    /// <summary>
    /// Appends <paramref name="text"/> to <paramref name="path"/>, creating its folder. A file already past
    /// <paramref name="maxBytes"/> is first moved aside to <c>.old</c>, replacing an older one.
    /// </summary>
    public static void Append(string path, long maxBytes, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && new FileInfo(path).Length > maxBytes)
            File.Move(path, path + ".old", overwrite: true);

        // Shared, so the file can be open in an editor while the app is writing to it.
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        stream.Write(Encoding.UTF8.GetBytes(text));
    }
}
