using System.Text;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace VatisSync.Core;

/// <summary>
/// One settings file per airport, <c>%APPDATA%\VatisSync\Airports\KSFO.toml</c>, so an airport's own rules and frequencies are
/// kept between sessions whether or not the airport is in the vATIS profile that is open. An airport that follows the default
/// rules and lists no frequencies has no file. Files are TOML so they can carry comments and be edited by hand: the
/// airport's frequency list is only ever written there.
/// </summary>
public sealed class AirportFileStore(string? folder = null) : IDisposable
{
    public void Dispose() => _watcher?.Dispose();

    public string Folder { get; } = folder ?? DefaultFolder;

    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VatisSync", "Airports");

    /// <summary>Raised when a file cannot be read or written. The text is ready to show the user.</summary>
    public event Action<string>? Warning;

    /// <summary>The file for this airport (it may not exist).</summary>
    public string PathFor(string icao) => Path.Combine(Folder, icao.ToUpperInvariant() + ".toml");

    /// <summary>The airport's own settings, or null if it has no file (it follows the defaults) or the file is unusable.</summary>
    public AirportSettings? Load(string icao)
    {
        if (Icao.Normalize(icao) is not { } valid) return null;
        var path = PathFor(valid);
        if (!File.Exists(path)) return null;
        return TryRead(valid, path);
    }

    /// <summary>
    /// Reads the airport's file again after it changed on disk. Unlike <see cref="Load"/>, a file that cannot be read is left
    /// where it is (the user may still be editing it): this warns and returns false.
    /// </summary>
    /// <param name="settings">The settings, or null if the airport has no file.</param>
    public bool TryReload(string icao, out AirportSettings? settings)
    {
        settings = null;
        if (Icao.Normalize(icao) is not { } valid) return false;
        var path = PathFor(valid);
        try
        {
            if (!File.Exists(path)) return true;
            settings = Parse(File.ReadAllText(path));
            return true;
        }
        catch (Exception ex) when (ex is TomlException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Warning?.Invoke(Messages.Get(Msg.AirportsReadFailed, new { icao = valid, path, reason = ex.Message }));
            return false;
        }
    }

    /// <summary>True when both would be written to the file the same way.</summary>
    public static bool SameSettings(AirportSettings a, AirportSettings b) =>
        ToToml("XXXX", a.Cleaned()) == ToToml("XXXX", b.Cleaned());

    /// <summary>Raised (on a background thread) with the ICAO of an airport whose file was created, changed or deleted.</summary>
    public event Action<string>? FileChanged;

    private FileSystemWatcher? _watcher;

    /// <summary>Starts raising <see cref="FileChanged"/>. Creates the folder if needed, so there is something to watch.</summary>
    public void StartWatching()
    {
        if (_watcher is not null) return;
        try
        {
            Directory.CreateDirectory(Folder);
            _watcher = new FileSystemWatcher(Folder, "*.toml")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            _watcher.Changed += OnFileEvent;
            _watcher.Created += OnFileEvent;
            _watcher.Deleted += OnFileEvent;
            _watcher.Renamed += (_, e) =>
            {
                Raise(e.OldFullPath);
                Raise(e.FullPath);
            };
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Warning?.Invoke(Messages.Get(Msg.AirportsFolderFailed, new { path = Folder, reason = ex.Message }));
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e) => Raise(e.FullPath);

    private void Raise(string path)
    {
        if (!path.EndsWith(".toml", StringComparison.OrdinalIgnoreCase)) return;
        if (Icao.Normalize(Path.GetFileNameWithoutExtension(path)) is { } icao) FileChanged?.Invoke(icao);
    }

    /// <summary>Every airport that has a usable file, by ICAO.</summary>
    public IReadOnlyDictionary<string, AirportSettings> LoadAll()
    {
        var result = new Dictionary<string, AirportSettings>();
        if (!Directory.Exists(Folder)) return result;
        try
        {
            foreach (var file in Directory.EnumerateFiles(Folder, "*.toml"))
            {
                if (Icao.Normalize(Path.GetFileNameWithoutExtension(file)) is not { } icao) continue;
                if (TryRead(icao, file) is { } settings) result[icao] = settings;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning?.Invoke(Messages.Get(Msg.AirportsFolderFailed, new { path = Folder, reason = ex.Message }));
        }
        return result;
    }

    /// <summary>
    /// Writes the airport's settings, or removes its file when it follows the defaults everywhere (nothing to keep).
    /// Returns false if that failed.
    /// </summary>
    public bool Save(string icao, AirportSettings settings)
    {
        if (Icao.Normalize(icao) is not { } valid) return false;
        icao = valid;
        var path = PathFor(icao);
        try
        {
            var cleaned = settings.Cleaned();
            if (cleaned.IsDefault)
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }

            Directory.CreateDirectory(Folder);
            var temp = path + ".tmp";
            File.WriteAllText(temp, ToToml(icao, cleaned), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true); // never leaves a half-written file behind
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning?.Invoke(Messages.Get(Msg.AirportsSaveFailed, new { icao, path, reason = ex.Message }));
            return false;
        }
    }

    /// <summary>
    /// The airport's file, created with an explanation and an example first if it has none, so the user can open it to list
    /// frequencies. Returns null (and warns) if it could not be created.
    /// </summary>
    public string? EnsureFile(string icao)
    {
        if (Icao.Normalize(icao) is not { } valid) return null;
        var path = PathFor(valid);
        try
        {
            if (File.Exists(path)) return path;
            Directory.CreateDirectory(Folder);
            File.WriteAllText(path, StarterToml(valid), new UTF8Encoding(false));
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning?.Invoke(Messages.Get(Msg.AirportsSaveFailed, new { icao = valid, path, reason = ex.Message }));
            return null;
        }
    }

    // Reading

    private AirportSettings? TryRead(string icao, string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is TomlException or InvalidDataException)
        {
            // Keep what the user wrote, out of the way, so the next save cannot destroy it.
            var backup = path + ".broken";
            try { File.Move(path, backup, overwrite: true); }
            catch (Exception move) when (move is IOException or UnauthorizedAccessException) { backup = path; }
            Warning?.Invoke(Messages.Get(Msg.AirportsReadFailed, new { icao, path = backup, reason = ex.Message }));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning?.Invoke(Messages.Get(Msg.AirportsReadFailed, new { icao, path, reason = ex.Message }));
            return null;
        }
    }

    /// <summary>Reads the text of an airport file. Unknown keys are ignored; values that make no sense are skipped.</summary>
    public static AirportSettings Parse(string toml)
    {
        var table = TomlSerializer.Deserialize<TomlTable>(toml) ?? [];

        var rules = new List<string>();
        if (table.TryGetValue("disabled-rules", out var r) && r is TomlArray array)
            rules.AddRange(array.OfType<string>().Where(s => !string.IsNullOrWhiteSpace(s)));

        var list = new List<AirportFrequency>();
        if (table.TryGetValue("frequency", out var l) && l is TomlTableArray entries)
        {
            foreach (var entry in entries)
            {
                if (!entry.TryGetValue("frequency", out var q) || q is not string text || string.IsNullOrWhiteSpace(text)) continue;
                list.Add(new AirportFrequency(text.Trim(), Text(entry, "name"), Text(entry, "login")));
            }
        }

        var frequencies = new Dictionary<FrequencyRole, FrequencySetting>();
        if (table.TryGetValue("positions", out var f) && f is TomlTable positions)
        {
            foreach (var (name, value) in positions)
            {
                if (!Enum.TryParse<FrequencyRole>(name, ignoreCase: true, out var role) || value is not TomlTable entry) continue;
                if (!entry.TryGetValue("mode", out var m) || m is not string modeText || ModeFrom(modeText) is not { } mode) continue;
                frequencies[role] = new FrequencySetting(mode, mode == FrequencyMode.Override ? Text(entry, "frequency") : null);
            }
        }

        return new AirportSettings
        {
            // "use-default-rules" is the name files written before the rename to global rules used; it is still read.
            UseDefaultRules = !((table.TryGetValue("use-global-rules", out var ur) || table.TryGetValue("use-default-rules", out ur))
                                && ur is false),
            DisabledRules = rules,
            FrequencyList = list,
            Frequencies = frequencies,
        };
    }

    private static string? Text(TomlTable table, string key) =>
        table.TryGetValue(key, out var v) && v is string s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    // In the file the modes are written as the user sees them: "Remove" and "Replace".
    private static FrequencyMode? ModeFrom(string text) => text.Trim().ToLowerInvariant() switch
    {
        "remove" => FrequencyMode.Remove,
        "replace" => FrequencyMode.Override,
        _ => null,
    };

    private static string ModeText(FrequencyMode mode) => mode == FrequencyMode.Override ? "Replace" : mode.ToString();

    // Writing

    /// <summary>The text of an airport file: short comments explaining it, then the settings.</summary>
    public static string ToToml(string icao, AirportSettings settings)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# vATIS-Sync settings for {icao.ToUpperInvariant()} only.");
        sb.AppendLine("# The app writes this file whenever you change this airport's settings. You can edit it by hand; the app");
        sb.AppendLine("# reads it again when it changes. Comments you add are not kept the next time the app saves it.");
        sb.AppendLine();
        sb.AppendLine("# true: this airport uses the global rules chosen in Settings. false: it uses its own local rules below.");
        sb.AppendLine($"use-global-rules = {Bool(settings.UseDefaultRules)}");
        sb.AppendLine("# Built-in rules switched OFF for this airport (only used when use-global-rules is false).");
        sb.AppendLine("# Rule names: " + string.Join(", ", BuiltInRules.All.Select(r => r.Id)));
        sb.AppendLine($"disabled-rules = [{string.Join(", ", settings.DisabledRules.Select(Quote))}]");
        sb.AppendLine();
        AppendFrequencyHelp(sb);
        foreach (var entry in settings.FrequencyList)
        {
            sb.AppendLine("[[frequency]]");
            sb.AppendLine($"frequency = {Quote(entry.Frequency)}");
            if (entry.Name is { } name) sb.AppendLine($"name = {Quote(name)}");
            if (entry.Login is { } login) sb.AppendLine($"login = {Quote(login)}");
            sb.AppendLine();
        }
        AppendPositionsHelp(sb);
        sb.AppendLine("[positions]");
        foreach (var (role, setting) in settings.Frequencies.OrderBy(kv => kv.Key))
        {
            if (setting.Mode == FrequencyMode.Off) continue;
            sb.Append($"{role} = {{ mode = {Quote(ModeText(setting.Mode))}");
            if (setting.Mode == FrequencyMode.Override && !string.IsNullOrWhiteSpace(setting.Frequency))
                sb.Append($", frequency = {Quote(setting.Frequency!)}");
            sb.AppendLine(" }");
        }
        return sb.ToString();
    }

    /// <summary>The file a new airport starts with: the defaults, and a commented example of a listed frequency.</summary>
    public static string StarterToml(string icao)
    {
        var sb = new StringBuilder(ToToml(icao, new AirportSettings()));
        var at = sb.ToString().IndexOf("# What to do with each position", StringComparison.Ordinal);
        sb.Insert(at, """
            # Example (remove the # at the start of the lines below to use it):
            # [[frequency]]
            # frequency = "121.800"
            # name = "Ground South"
            # login = "SFO_S_GND"

            """.ReplaceLineEndings());
        return sb.ToString();
    }

    private static void AppendFrequencyHelp(StringBuilder sb)
    {
        sb.AppendLine("# This airport's frequencies, one [[frequency]] block each. They are offered on the airport's Settings tab.");
        sb.AppendLine("# frequency is required, such as \"121.800\". name and login (the VATSIM login) are optional and only label it.");
    }

    private static void AppendPositionsHelp(StringBuilder sb)
    {
        sb.AppendLine("# What to do with each position: mode is \"Remove\" or \"Replace\". With \"Replace\", frequency is one listed above.");
        sb.AppendLine("# Positions left out keep the real-world text. Positions: " + string.Join(", ", Enum.GetNames<FrequencyRole>()));
    }

    private static string Bool(bool value) => value ? "true" : "false";

    private static string Quote(string value) =>
        "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r") + "\"";
}
