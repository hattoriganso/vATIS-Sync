using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using VatisSync.Core;

namespace VatisSync.ViewModels;

public sealed partial class RuleToggle(string id, string name, string description, bool enabled, Action<RuleToggle> changed)
    : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Description { get; } = description;

    [ObservableProperty] private bool _enabled = enabled;

    partial void OnEnabledChanged(bool value) => changed(this);
}

/// <summary>
/// One entry of a position's dropdown: keep, remove, or replace with one of the airport's listed frequencies. A saved
/// frequency the list no longer has is shown but cannot be picked again (<see cref="Selectable"/> is false).
/// </summary>
public sealed record FrequencyChoice(FrequencyMode Mode, string? Frequency, string Label, bool Selectable = true)
{
    public FrequencySetting ToSetting() => new(Mode, Mode == FrequencyMode.Override ? Frequency : null);

    public override string ToString() => Label;
}

/// <summary>One position's frequency handling, chosen from a single dropdown.</summary>
public sealed partial class FrequencyRoleSetting : ObservableObject
{
    private readonly Action<FrequencyRoleSetting> _changed;

    public FrequencyRoleSetting(FrequencyRole role, string name, string example, IReadOnlyList<FrequencyChoice> listed,
        FrequencySetting? setting, Action<FrequencyRoleSetting> changed)
    {
        Role = role;
        Name = name;
        Example = example;
        _changed = changed;

        Choices = [FrequencySetEditor.Keep, FrequencySetEditor.Remove, .. listed];
        _selected = setting?.Mode switch
        {
            FrequencyMode.Remove => FrequencySetEditor.Remove,
            FrequencyMode.Override => listed.FirstOrDefault(c => c.Frequency == setting.Frequency?.Trim())
                                      ?? Unlisted(setting.Frequency),
            _ => FrequencySetEditor.Keep,
        };
    }

    // Kept on screen so a frequency removed from the file is not silently forgotten; the Summary explains it.
    private FrequencyChoice Unlisted(string? frequency)
    {
        var choice = new FrequencyChoice(FrequencyMode.Override, frequency?.Trim() ?? "",
            Messages.Get(Msg.ChoiceFrequencyNotListed, new { frequency = frequency?.Trim() ?? "" }), Selectable: false);
        Choices.Add(choice);
        return choice;
    }

    public FrequencyRole Role { get; }
    public string Name { get; }
    public string Example { get; }
    public List<FrequencyChoice> Choices { get; }

    [ObservableProperty] private FrequencyChoice _selected;

    public FrequencySetting ToSetting() => Selected.ToSetting();

    partial void OnSelectedChanged(FrequencyChoice value) => _changed(this);
}

/// <summary>The built-in rule switches for one scope: the defaults, or one airport's own copy.</summary>
public sealed class RuleSetEditor
{
    private readonly Action _changed;

    public RuleSetEditor(IEnumerable<string> disabled, Action changed)
    {
        _changed = changed;
        Load(disabled);
    }

    public ObservableCollection<RuleToggle> Rules { get; } = [];

    /// <summary>Replaces the switches without reporting a change (the caller decides what to save).</summary>
    public void Load(IEnumerable<string> disabled)
    {
        var off = disabled.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Rules.Clear();
        foreach (var r in BuiltInRules.All)
            Rules.Add(new RuleToggle(r.Id, r.Name, r.Description, !off.Contains(r.Id), _ => _changed()));
    }

    public List<string> Disabled => Rules.Where(r => !r.Enabled).Select(r => r.Id).ToList();
}

/// <summary>The frequency rows of one airport, offering the frequencies its file lists.</summary>
public sealed class FrequencySetEditor
{
    private readonly Action _changed;

    public static FrequencyChoice Keep { get; } = new(FrequencyMode.Off, null, Messages.Get(Msg.ChoiceFrequencyKeep));
    public static FrequencyChoice Remove { get; } = new(FrequencyMode.Remove, null, Messages.Get(Msg.ChoiceFrequencyRemove));

    private static readonly (FrequencyRole Role, string Name, string Example)[] Roles =
    [
        // The examples are real D-ATIS wording, so they stay as written.
        (FrequencyRole.ClearanceDelivery, Messages.Get(Msg.PositionClearanceDelivery), "CTC CD ON 121.7"),
        (FrequencyRole.Ground, Messages.Get(Msg.PositionGround), "GROUND CONTROL ON 121.9"),
        (FrequencyRole.Tower, Messages.Get(Msg.PositionTower), "TWR FREQ 118.5"),
        (FrequencyRole.Departure, Messages.Get(Msg.PositionDeparture), "DEPT FREQ IS 119.35"),
        (FrequencyRole.Approach, Messages.Get(Msg.PositionApproach), "ALL ARRS CTC APCH 124.0"),
        (FrequencyRole.Ramp, Messages.Get(Msg.PositionRamp), "RAMP CONTROL OPEN 126.225"),
        (FrequencyRole.Metering, Messages.Get(Msg.PositionMetering), "CONTACT GND METERING ON 121.67"),
        (FrequencyRole.Helicopter, Messages.Get(Msg.PositionHelicopter), "HELICOPTOR CONTROL OPEN ON 119.9"),
        (FrequencyRole.Other, Messages.Get(Msg.PositionOther), "RWY 9 FREQ 123.9"),
    ];

    public FrequencySetEditor(IReadOnlyList<AirportFrequency> list,
        IReadOnlyDictionary<FrequencyRole, FrequencySetting> settings, Action changed)
    {
        _changed = changed;
        Load(list, settings);
    }

    public ObservableCollection<FrequencyRoleSetting> Rows { get; } = [];

    /// <summary>The airport lists at least one usable frequency, so Replace choices are offered.</summary>
    public bool HasListed { get; private set; }

    /// <summary>Replaces the rows without reporting a change (the caller decides what to save).</summary>
    public void Load(IReadOnlyList<AirportFrequency> list, IReadOnlyDictionary<FrequencyRole, FrequencySetting> settings)
    {
        var listed = list.Where(f => f.IsUsable)
            .DistinctBy(f => f.Frequency.Trim())
            .Select(f => new FrequencyChoice(FrequencyMode.Override, f.Frequency.Trim(), LabelFor(f)))
            .ToList();
        HasListed = listed.Count > 0;
        Rows.Clear();
        foreach (var (role, name, example) in Roles)
            Rows.Add(new FrequencyRoleSetting(role, name, example, listed, settings.GetValueOrDefault(role), _ => _changed()));
    }

    public Dictionary<FrequencyRole, FrequencySetting> ToDictionary() =>
        Rows.Where(r => r.Selected.Mode != FrequencyMode.Off).ToDictionary(r => r.Role, r => r.ToSetting());

    /// <summary>A listed frequency as its dropdown entry: "Replace with 121.800, Ground South (SFO_S_GND)".</summary>
    public static string LabelFor(AirportFrequency f)
    {
        var frequency = f.Frequency.Trim();
        var label = (f.Name, f.Login) switch
        {
            ({ } name, { } login) => Messages.Get(Msg.FrequencyNameAndLogin, new { name, login }),
            ({ } name, null) => name,
            (null, { } login) => login,
            _ => null,
        };
        return label is null
            ? Messages.Get(Msg.ChoiceFrequencyReplace, new { frequency })
            : Messages.Get(Msg.ChoiceFrequencyReplaceLabeled, new { frequency, label });
    }

    /// <summary>The position's name as the settings show it, such as "Ground".</summary>
    public static string NameOf(FrequencyRole role) => Roles.First(r => r.Role == role).Name;
}
