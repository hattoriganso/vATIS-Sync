namespace VatisSync.Core;

/// <summary>What <see cref="FrequencyDetector.Check"/> makes of a typed override frequency.</summary>
public enum FrequencyCheck
{
    Ok,
    Missing,
    NotAFrequency,

    /// <summary>A number with decimals, but outside the airband.</summary>
    OutOfBand,
}

public static class FrequencyCheckText
{
    /// <summary>Why <paramref name="value"/> cannot be used as an override frequency, for the user; null when it can.</summary>
    public static string? Problem(string? value)
    {
        var v = value?.Trim() ?? "";
        return FrequencyDetector.Check(v) switch
        {
            FrequencyCheck.Ok => null,
            FrequencyCheck.Missing => Messages.Get(Msg.FrequencyMissing),
            FrequencyCheck.OutOfBand => Messages.Get(Msg.FrequencyOutOfBand, new { value = v }),
            _ => Messages.Get(Msg.FrequencyNotAFrequency, new { value = v }),
        };
    }
}
