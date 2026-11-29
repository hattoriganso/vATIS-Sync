using VatisSync.Core;

namespace VatisSync.Tests;

public static class TestKeys
{
    /// <summary>A station written as vATIS shows it: K("KMIA_A").</summary>
    public static StationKey K(string station) => StationKey.Parse(station);
}
