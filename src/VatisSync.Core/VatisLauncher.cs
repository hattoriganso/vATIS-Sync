using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VatisSync.Core;

/// <summary>Starts vATIS if it is not running, after making sure it will fetch the real ATIS letter.</summary>
public sealed class VatisLauncher : IVatisLauncher
{
    private readonly string _vatisDir;
    private readonly Func<bool> _isRunning;
    private readonly Func<string, bool> _start;

    /// <param name="vatisDir">Defaults to %LOCALAPPDATA%\org.vatsim.vatis.</param>
    /// <param name="isRunning">Whether a vATIS process exists; for tests.</param>
    /// <param name="start">Starts the program at the path and says whether it did; for tests.</param>
    public VatisLauncher(string? vatisDir = null, Func<bool>? isRunning = null, Func<string, bool>? start = null)
    {
        _vatisDir = vatisDir ?? Path.Combine(LocalAppData(), "org.vatsim.vatis");
        _isRunning = isRunning ?? (() => Process.GetProcessesByName("vATIS").Length > 0);
        _start = start ?? Start;
    }

    private static string LocalAppData() =>
        Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } fromEnvironment
            ? fromEnvironment
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public string ConfigPath => Path.Combine(_vatisDir, "AppConfig.json");
    public string ExePath => Path.Combine(_vatisDir, "current", "vATIS.exe");

    public LaunchResult EnsureRunning()
    {
        // Only ever a full path: a relative one would be looked up in whatever folder the app was started from.
        if (!Path.IsPathFullyQualified(ExePath)) return LaunchResult.NotFound;

        // A running vATIS may write its own copy of its settings when it exits, undoing an edit made now, so its file is
        // only changed while it is closed.
        if (_isRunning())
            return AutoFetchIsOff(ConfigPath) ? LaunchResult.AlreadyRunningWithoutLetterFetch : LaunchResult.AlreadyRunning;
        if (!File.Exists(ExePath)) return LaunchResult.NotFound;

        EnableAutoFetchAtisLetter(ConfigPath);
        return _start(ExePath) ? LaunchResult.Started : LaunchResult.NotFound;
    }

    private static bool Start(string exePath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Whether vATIS's settings have <c>autoFetchAtisLetter</c> set to false. Only reads; never throws.</summary>
    public static bool AutoFetchIsOff(string configPath) =>
        Read(configPath)?["autoFetchAtisLetter"] is JsonValue v && v.GetValueKind() == JsonValueKind.False;

    private static JsonObject? Read(string configPath)
    {
        try
        {
            return File.Exists(configPath) ? JsonNode.Parse(File.ReadAllText(configPath)) as JsonObject : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sets <c>autoFetchAtisLetter</c> to true if the key exists.
    /// Returns true if the file was changed. Never throws; a missing or unreadable file is left alone.
    /// </summary>
    public static bool EnableAutoFetchAtisLetter(string configPath)
    {
        var temp = configPath + ".vatis-sync.tmp";
        try
        {
            if (Read(configPath) is not { } config) return false;
            if (config["autoFetchAtisLetter"] is not JsonValue current || current.GetValueKind() == JsonValueKind.True)
                return false;

            config["autoFetchAtisLetter"] = true;
            // Through a temporary file, so vATIS's settings are never left half-written.
            File.WriteAllText(temp, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, configPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}
