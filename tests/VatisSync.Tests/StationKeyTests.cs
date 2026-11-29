using VatisSync.Core;

namespace VatisSync.Tests;

public class StationKeyTests
{
    [Theory]
    [InlineData("KSFO", "Combined", "KSFO")]
    [InlineData("KMIA", "Arrival", "KMIA_A")]
    [InlineData("KMIA", "Departure", "KMIA_D")]
    [InlineData("kmia", "Arrival", "KMIA_A")]
    [InlineData(" KSFO ", "Combined", "KSFO")]
    [InlineData("KSFO", "Something new", "KSFO")] // a type vATIS may add later is treated as combined
    public void Built_from_what_vatis_reports(string name, string type, string written) =>
        Assert.Equal(written, StationKey.From(name, type)!.Value.ToString());

    [Theory]
    [InlineData("ABC")]
    [InlineData("KSFO1")]
    [InlineData("KSFÖ")]
    [InlineData("K_FO")]
    [InlineData("")]
    public void A_station_whose_name_is_not_an_airport_code_has_no_key(string name) =>
        Assert.Null(StationKey.From(name, "Combined"));

    [Theory]
    [InlineData("KSFO", AtisKind.Combined)]
    [InlineData("KMIA_A", AtisKind.Arrival)]
    [InlineData("KMIA_D", AtisKind.Departure)]
    [InlineData("kmia_d", AtisKind.Departure)]
    public void Parse_reads_the_written_form(string text, AtisKind kind)
    {
        var key = StationKey.Parse(text);
        Assert.Equal(text.ToUpperInvariant(), key.ToString());
        Assert.Equal(kind, key.Kind);
        Assert.Equal(text[..4].ToUpperInvariant(), key.Icao);
    }

    [Theory]
    [InlineData("KSFO_X")]
    [InlineData("KSF")]
    [InlineData("KSFO_")]
    [InlineData("KSFO_AA")]
    public void Parse_rejects_anything_else(string text) =>
        Assert.Throws<FormatException>(() => StationKey.Parse(text));

    [Fact]
    public void Each_kind_names_its_atis_the_way_vatis_and_the_feed_do()
    {
        Assert.Equal((null, "combined"), (K("KSFO").VatisAtisType, K("KSFO").DatisType));
        Assert.Equal(("Arrival", "arr"), (K("KMIA_A").VatisAtisType, K("KMIA_A").DatisType));
        Assert.Equal(("Departure", "dep"), (K("KMIA_D").VatisAtisType, K("KMIA_D").DatisType));
    }

    [Fact]
    public void Keys_compare_by_value_and_sort_as_written()
    {
        Assert.Equal(K("KMIA_A"), StationKey.From("kmia", "Arrival"));
        Assert.NotEqual(K("KMIA_A"), K("KMIA_D"));
        Assert.Equal([K("KMIA"), K("KMIA_A"), K("KMIA_D"), K("KSFO")], new[] { K("KSFO"), K("KMIA_D"), K("KMIA"), K("KMIA_A") }.Order());
    }

    [Theory]
    [InlineData("KSFO", "KSFO")]
    [InlineData(" ksfo ", "KSFO")]
    [InlineData("PHNL", "PHNL")]
    [InlineData("K1A5", "K1A5")]
    [InlineData("KSFÖ", null)]
    [InlineData("KSF", null)]
    [InlineData("KSFOO", null)]
    [InlineData("K/FO", null)]
    [InlineData(null, null)]
    public void One_rule_for_an_airport_code(string? value, string? normalized) =>
        Assert.Equal(normalized, Icao.Normalize(value));

    [Fact]
    public void The_sync_only_takes_profile_stations_with_the_preset_and_an_airport_code()
    {
        var datis = ProfileAirports.Datis([
            new VatisStation("1", "KSFO", "Combined", ["D-ATIS"]),
            new VatisStation("2", "KSFO1", "Combined", ["D-ATIS"]), // not an airport code: never synced
            new VatisStation("3", "KOAK", "Combined", ["Manual"]),
        ]);
        Assert.Equal([("1", K("KSFO"))], datis.Select(d => (d.Station.Id, d.Key)));
    }
}
