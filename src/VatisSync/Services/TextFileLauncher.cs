using System.Diagnostics;
using System.IO;

namespace VatisSync.Services;

/// <summary>Opens one of the app's own text files (rules, an airport's settings) in the user's editor.</summary>
public static class TextFileLauncher
{
    /// <summary>Throws IOException, UnauthorizedAccessException or Win32Exception when it cannot be opened.</summary>
    public static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Windows often has no program for .toml files; Notepad is always there.
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
        }
    }
}
