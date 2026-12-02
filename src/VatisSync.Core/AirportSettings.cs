namespace VatisSync.Core;

/// <summary>The rules and frequency handling that apply to one airport, once defaults have been resolved.</summary>
public sealed record AirportRules(
    IReadOnlyList<string> DisabledRules,
    IReadOnlyDictionary<FrequencyRole, FrequencySetting> Frequencies);

/// <summary>
/// One airport's own choices. The rules either follow the defaults in <see cref="AppSettings"/> or are a complete copy.
/// Frequencies have no defaults: every airport lists its own and chooses, per position, what to do.
/// </summary>
public sealed record AirportSettings
{
    public bool UseDefaultRules { get; init; } = true;

    /// <summary>Built-in rule ids switched off for this airport. Only used when <see cref="UseDefaultRules"/> is false.</summary>
    public List<string> DisabledRules { get; init; } = [];

    /// <summary>This airport's frequencies, as written in its file. Kept as written, usable or not, so a save never loses them.</summary>
    public List<AirportFrequency> FrequencyList { get; init; } = [];

    /// <summary>
    /// What to do with each position's frequencies. Positions not listed keep the real text. An Override names a frequency
    /// from <see cref="FrequencyList"/>.
    /// </summary>
    public Dictionary<FrequencyRole, FrequencySetting> Frequencies { get; init; } = [];

    /// <summary>Nothing customized, so there is nothing worth storing.</summary>
    public bool IsDefault => UseDefaultRules && FrequencyList.Count == 0 && Frequencies.Count == 0;

    /// <summary>The listed frequency an Override names, if it is listed and usable.</summary>
    public AirportFrequency? Listed(string? frequency) =>
        FrequencyList.FirstOrDefault(f => f.IsUsable && string.Equals(f.Frequency.Trim(), frequency?.Trim(), StringComparison.Ordinal));

    /// <summary>
    /// The effective rules for this airport given the default rules. An Override whose frequency is not in the list (or not
    /// usable) is left out, so that position keeps the real text; the Summary explains why.
    /// </summary>
    public AirportRules Resolve(IReadOnlyList<string> defaultRules) => new(
        UseDefaultRules ? defaultRules : DisabledRules,
        Frequencies
            .Where(kv => kv.Value.Mode != FrequencyMode.Override || Listed(kv.Value.Frequency) is not null)
            .ToDictionary(kv => kv.Key, kv => kv.Value with { Frequency = kv.Value.Frequency?.Trim() }));

    internal AirportSettings Cleaned() => this with
    {
        DisabledRules = (DisabledRules ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().ToList(),
        FrequencyList = (FrequencyList ?? [])
            .Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Frequency))
            .Select(f => new AirportFrequency(f.Frequency.Trim(), Blank(f.Name), Blank(f.Login)))
            .ToList(),
        Frequencies = (Frequencies ?? [])
            .Where(kv => kv.Value is not null && kv.Value.Mode != FrequencyMode.Off)
            .ToDictionary(kv => kv.Key, kv => kv.Value with
            {
                Frequency = kv.Value.Mode == FrequencyMode.Override ? kv.Value.Frequency?.Trim() : null,
            }),
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
