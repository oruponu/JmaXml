using System.Collections.Immutable;

namespace JmaXml.Generator;

public sealed record CompactLayout(string Prefix, string XsdType, ImmutableArray<string> BodyElements)
{
    public ImmutableArray<ImmutableArray<ElementModel>> Groups(TypeModel type) =>
    [
        .. type.Elements
            .Where(e => e.MinOccurs == 0 && !BodyElements.Contains(e.Name))
            .Chunk(CompactLayouts.GroupSize)
            .Select(g => g.ToImmutableArray()),
    ];
}

public static class CompactLayouts
{
    public const int GroupSize = 8;

    // Body elements are chosen by how often they occur in the bundled samples,
    // to keep the total allocation of bodies and groups small without
    // noticeably increasing it for any one kind of telegram.
    public static ImmutableArray<CompactLayout> Default { get; } =
    [
        new("jmx_mete", "type.Property",
        [
            "SignificancyPart",
            "WarningPeriod",
            "AdvisoryPeriod",
            "CriteriaPeriod",
            "WindDirectionPart",
            "WindSpeedPart",
            "WaveHeightPart",
            "FiftyKtWindProbabilityPart",
            "ClimateValuesPart",
        ]),
        new("jmx_mete", "type.Area", ["Code", "Prefecture", "PrefectureCode"]),
        new("jmx_mete", "type.Item", ["Area", "ChangeStatus"]),
        new("jmx_mete", "type.NextKind", []),
        new("jmx_mete", "type.Significancy", ["Condition"]),
        new("jmx_mete", "type.BaseSignificancy", ["Significancy"]),
        new("jmx_mete", "type.WindDirectionPart", ["Base", "WindDirection"]),
        new("jmx_mete", "type.WindSpeedPart", ["Base", "WindSpeedLevel"]),
        new("jmx_seis", "type.IntensityPref", ["MaxInt", "Area"]),
        new("jmx_seis", "type.IntensityCity", ["MaxInt", "IntensityStation"]),
        new("jmx_seis", "type.IntensityStation", ["Int"]),
        new("jmx_seis", "type.FirstHeight", ["ArrivalTime", "Condition", "Initial", "Revise"]),
        new("jmx_ib", "type.area", ["Code"]),
    ];

    public static ImmutableArray<string> Validate(SchemaModel schema, ImmutableArray<CompactLayout> layouts)
    {
        var errors = ImmutableArray.CreateBuilder<string>();
        foreach (var layout in layouts)
        {
            var type = schema.Namespace(layout.Prefix)?.Types.FirstOrDefault(t => t.XsdName == layout.XsdType);
            if (type is null)
            {
                errors.Add($"{layout.Prefix}:{layout.XsdType}: type not found");
                continue;
            }
            foreach (var name in layout.BodyElements.Where(n => !type.Elements.Any(e => e.Name == n && e.MinOccurs == 0)))
            {
                errors.Add($"{layout.XsdType}/{name}: not an optional element");
            }
        }
        return errors.ToImmutable();
    }
}
