using Tomlyn;
using Tomlyn.Model;

namespace VatisSync.Core;

/// <summary>
/// The user's own per-airport text cleanup rules, read from a local file (nothing is downloaded), by default
/// <c>%APPDATA%\VatisSync\replacements.toml</c>. The file is re-read whenever it changes, so edits take effect on the
/// next refresh without restarting.
/// <para>
/// File format (TOML): one table per airport, one line per rule, applied in the order written:
/// <c>[KSFO]</c> then <c>'CLSD' = 'CLOSED'</c>. Keys are regular expressions (.NET syntax), best written in single
/// quotes so a backslash needs no escaping; an empty replacement removes the match, along with any trailing <c>, . ;</c>.
/// </para>
/// </summary>
public sealed class LocalReplacementStore : IReplacementSource
{
    private readonly string? _userFilePath;

    // The sync asks from its own thread and the Summary from the window's, so the file is re-read under a lock.
    private readonly object _lock = new();
    private (DateTime WriteTimeUtc, long Length)? _userFileStamp;
    private Dictionary<string, ReplacementRules> _user = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised (not thrown) when the user's file can't be read or parsed. The last good copy stays in use.</summary>
    public event Action<string>? Warning;

    /// <param name="userFilePath">Null disables the user file.</param>
    public LocalReplacementStore(string? userFilePath = null) => _userFilePath = userFilePath;

    public static string DefaultUserFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VatisSync", "replacements.toml");

    public Task<IReadOnlyDictionary<string, ReplacementRules>> GetAsync(
        IEnumerable<string> airports, CancellationToken ct = default)
    {
        var result = new Dictionary<string, ReplacementRules>(StringComparer.OrdinalIgnoreCase);
        string? warning;
        lock (_lock)
        {
            warning = ReloadUserFileIfChanged();
            foreach (var a in airports.Distinct(StringComparer.OrdinalIgnoreCase))
                if (_user.TryGetValue(a, out var rules)) result[a] = rules;
        }
        if (warning is not null) Warning?.Invoke(warning); // outside the lock: a listener never holds up the store
        return Task.FromResult<IReadOnlyDictionary<string, ReplacementRules>>(result);
    }

    /// <summary>Re-reads the file if its time or size changed. Returns a warning for the user, once per bad edit.</summary>
    private string? ReloadUserFileIfChanged()
    {
        if (_userFilePath is null) return null;

        (DateTime, long)? stamp = null;
        try
        {
            var info = new FileInfo(_userFilePath);
            if (info.Exists) stamp = (info.LastWriteTimeUtc, info.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        if (stamp == _userFileStamp) return null;
        _userFileStamp = stamp;

        if (stamp is null)
        {
            // File removed (or never existed): no user rules.
            _user = new(StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            try
            {
                var parsed = Parse(ReadSharing(_userFilePath));
                if (parsed is null) return Messages.Get(Msg.RulesInvalidFile, new { path = _userFilePath }); // keep the last good rules
                _user = parsed;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Messages.Get(Msg.RulesReadFailed, new { path = _userFilePath, reason = ex.Message });
            }
        }
        return null;
    }

    /// <summary>
    /// The rules by airport, in the order written. Returns null if the text isn't valid TOML. Anything that is not an airport
    /// table, and any rule whose replacement is not text, is left out. A pattern written twice keeps the last replacement.
    /// </summary>
    public static Dictionary<string, ReplacementRules>? Parse(string toml)
    {
        TomlTable root;
        try
        {
            root = TomlSerializer.Deserialize<TomlTable>(toml) ?? [];
        }
        catch (Exception ex) when (ex is TomlException or InvalidDataException)
        {
            return null;
        }

        var all = new Dictionary<string, ReplacementRules>(StringComparer.OrdinalIgnoreCase);
        foreach (var (airport, value) in root)
        {
            if (value is not TomlTable table) continue;
            var rules = new List<KeyValuePair<string, string>>();
            foreach (var (pattern, replacement) in table)
                if (replacement is string text) rules.Add(new(pattern, text));
            all[airport] = rules;
        }
        return all;
    }

    /// <summary>
    /// Reads the file without ever stopping the user's editor from saving it, and tries again briefly if the editor has it
    /// open for writing at that moment.
    /// </summary>
    private static string ReadSharing(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < 3 && File.Exists(path))
            {
                Thread.Sleep(50);
            }
        }
    }
}

/// <summary>Use when cleanup rules are turned off.</summary>
public sealed class NoReplacements : IReplacementSource
{
    public Task<IReadOnlyDictionary<string, ReplacementRules>> GetAsync(
        IEnumerable<string> airports, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<string, ReplacementRules>>(
            new Dictionary<string, ReplacementRules>());
}
