using System.Collections.Immutable;
using System.Text.Json;

namespace JmaXml.Tests;

public class CompactRecordTests
{
    private static readonly Meteorology.Property Bare = new() { Type = "風" };

    private static readonly Meteorology.ForecastTerm Term = new() { Term = "夕方" };

    private static readonly Meteorology.WarningAreaPart WarningArea = new()
    {
        Type = "暴風域",
        WindSpeed = [new ElementBasis.WindSpeed { Type = "風速", Value = 25f }],
        Circle = new ElementBasis.Circle(),
    };

    private static ImmutableArray<Meteorology.Item> ParsedItems() =>
        Assert.IsType<Meteorology.Body>(Report.Parse(File.ReadAllText(Path.Combine(Fixtures.Synthetic, "flash-report-unobserved-elements.xml"))).Body)
            .MeteorologicalInfos[0].MeteorologicalInfo[0].Item;

    [Fact]
    public void Empty_array_to_value_and_back_equals_the_original()
    {
        var filled = Bare with { WarningAreaPart = [WarningArea] };
        Assert.Same(WarningArea, Assert.Single(filled.WarningAreaPart));
        var cleared = filled with { WarningAreaPart = [] };
        Assert.True(cleared.WarningAreaPart.IsEmpty);
        Assert.Equal(Bare, cleared);
        Assert.Equal(Bare.GetHashCode(), cleared.GetHashCode());
    }

    [Fact]
    public void Default_array_stays_distinct_from_empty()
    {
        var unset = Bare with { WarningAreaPart = default };
        Assert.True(unset.WarningAreaPart.IsDefault);
        Assert.NotEqual(Bare, unset);
        var emptied = unset with { WarningAreaPart = [] };
        Assert.False(emptied.WarningAreaPart.IsDefault);
        Assert.Equal(Bare, emptied);
    }

    [Fact]
    public void Changing_one_member_keeps_the_others_in_the_same_group()
    {
        var both = new Meteorology.Property { Type = "風", PeakTime = Term, WarningAreaPart = [WarningArea] };
        Assert.Same(Term, both.PeakTime);
        Assert.Same(WarningArea, Assert.Single(both.WarningAreaPart));
        var one = both with { PeakTime = null };
        Assert.Null(one.PeakTime);
        Assert.Same(WarningArea, Assert.Single(one.WarningAreaPart));
    }

    [Fact]
    public void With_does_not_change_the_original()
    {
        var other = new Meteorology.ForecastTerm { Term = "明け方" };
        var first = Bare with { PeakTime = Term };
        var second = first with { PeakTime = other };
        Assert.Same(Term, first.PeakTime);
        Assert.Same(other, second.PeakTime);
        Assert.Null(Bare.PeakTime);
    }

    [Fact]
    public void Reference_member_set_and_cleared_equals_the_original()
    {
        var cleared = (Bare with { PeakTime = Term }) with { PeakTime = null };
        Assert.Equal(Bare, cleared);
        Assert.Equal(Bare.GetHashCode(), cleared.GetHashCode());
    }

    [Fact]
    public void Parsed_instance_equals_one_built_with_the_same_values()
    {
        var items = ParsedItems();
        var property = items[0].Kind[0].Property[0];
        var builtProperty = new Meteorology.Property
        {
            Type = property.Type,
            PrecipitationPart = property.PrecipitationPart,
            SunshinePart = property.SunshinePart,
            ReliabilityValuePart = property.ReliabilityValuePart,
        };
        Assert.Equal(property, builtProperty);
        Assert.Equal(property.GetHashCode(), builtProperty.GetHashCode());
        var area = items[2].Area!;
        var builtArea = new Meteorology.Area
        {
            Name = area.Name,
            PrefectureList = area.PrefectureList,
            PrefectureCodeList = area.PrefectureCodeList,
            SubPrefectureList = area.SubPrefectureList,
            SubPrefectureCodeList = area.SubPrefectureCodeList,
            CityList = area.CityList,
            CityCodeList = area.CityCodeList,
        };
        Assert.Equal(area, builtArea);
        Assert.Equal(area.GetHashCode(), builtArea.GetHashCode());
    }

    [Fact]
    public void Json_round_trip_preserves_values()
    {
        var item = ParsedItems()[0];
        var property = JsonSerializer.Serialize(item.Kind[0].Property[0]);
        Assert.Contains("\"ReliabilityValue\":[{", property, StringComparison.Ordinal);
        Assert.Equal(property, JsonSerializer.Serialize(JsonSerializer.Deserialize<Meteorology.Property>(property)), StringComparer.Ordinal);
        var area = JsonSerializer.Serialize(item.Area);
        Assert.Contains("\"SubCityCode\":\"0154301\"", area, StringComparison.Ordinal);
        Assert.Equal(area, JsonSerializer.Serialize(JsonSerializer.Deserialize<Meteorology.Area>(area)), StringComparer.Ordinal);
    }

    [Fact]
    public void ToString_shows_group_members_but_not_the_storage()
    {
        var text = (Bare with { PeakTime = Term }).ToString();
        Assert.Contains("PeakTime = ForecastTerm {", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Extra0", text, StringComparison.Ordinal);
    }
}
