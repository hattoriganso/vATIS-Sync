using System.Text.Json;

namespace VatisSync.Core;

/// <summary>
/// The user's own per-airport text cleanup rules, read from a local file (nothing is downloaded), by default
/// <c>%APPDATA%\VatisSync\replacements.json</c>. The file is re-read whenever it changes, so edits take effect on the
/// next refresh without restarting.
/// <para>
/// File format: <c>{"replacements": {"KSFO": {"regex": "replacement"}}}</c>. Keys are regular expressions
/// (.NET syntax); an empty replacement removes the match, along with any trailing <c>, . ;</c>.
/// </para>
/// </summary>
public sealed class LocalReplacementStore : IReplacementSource
{
    private readonly string? _userFilePath;

    private (DateTime WriteTimeUtc, long Length)? _userFileStamp;
    private Dictionary<string, ReplacementRules> _user = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised (not thrown) when the user's file can't be read or parsed. The last good copy stays in use.</summary>
    public event Action<string>? Warning;

    /// <param name="userFilePath">Null disables the user file.</param>
    public LocalReplacementStore(string? userFilePath = null) => _userFilePath = userFilePath;

    public static string DefaultUserFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VatisSync", "replacements.json");

    public Task<IReadOnlyDictionary<string, ReplacementRules>> GetAsync(
        IEnumerable<string> airports, CancellationToken ct = default)
    {
        ReloadUserFileIfChanged();

        var result = new Dictionary<string, ReplacementRules>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in airports.Distinct(StringComparer.OrdinalIgnoreCase))
            if (_user.TryGetValue(a, out var rules)) result[a] = rules;
        return Task.FromResult<IReadOnlyDictionary<string, ReplacementRules>>(result);
    }

    private void ReloadUserFileIfChanged()
    {
        if (_userFilePath is null) return;

        (DateTime, long)? stamp = null;
        try
        {
            var info = new FileInfo(_userFilePath);
            if (info.Exists) stamp = (info.LastWriteTimeUtc, info.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        if (stamp == _userFileStamp) return;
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
                var parsed = Parse(File.ReadAllText(_userFilePath));
                if (parsed is null)
                {
                    Warning?.Invoke(Messages.Get(Msg.RulesInvalidFile, new { path = _userFilePath }));
                    return; // keep the last good user rules
                }
                _user = parsed;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Warning?.Invoke(Messages.Get(Msg.RulesReadFailed, new { path = _userFilePath, reason = ex.Message }));
                return;
            }
        }
    }

    /// <summary>Returns null if the JSON isn't a valid rules file.</summary>
    public static Dictionary<string, ReplacementRules>? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("replacements", out var reps) ||
                reps.ValueKind != JsonValueKind.Object)
                return null;

            var all = new Dictionary<string, ReplacementRules>(StringComparer.OrdinalIgnoreCase);
            foreach (var airport in reps.EnumerateObject())
            {
                if (airport.Value.ValueKind != JsonValueKind.Object) continue;
                var rules = new List<KeyValuePair<string, string>>();
                foreach (var rule in airport.Value.EnumerateObject())
                    if (rule.Value.ValueKind == JsonValueKind.String)
                        rules.Add(new(rule.Name, rule.Value.GetString()!));
                all[airport.Name] = rules;
            }
            return all;
        }
        catch (JsonException)
        {
            return null;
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
