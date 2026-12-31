namespace JmaXml.Tests;

[CollectionDefinition(DisableParallelization = true)]
public class AllocationCollection;

// The element name table is shared by the whole process, so other tests must not replace its entries during a measurement.
[Collection<AllocationCollection>]
public class AllocationTests
{
    [Theory]
    [InlineData("77_01_27_240613_VXSE45.xml", 36_900)]
    [InlineData("32-39_11_05_240613_VXSE53.xml", 655_000)]
    [InlineData("15_18_01_250630_VPWS50.xml", 6_880_000)]
    [InlineData("73_03_01_220210_VPRN50.xml", 5_120_000)]
    [InlineData("../synthetic/target-datetime-nil.xml", 2_450)]
    public void Parse_allocates_within_budget(string file, long budget)
    {
        var xml = Fixtures.Sample(file);
        Report.Parse(xml);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var report = Report.Parse(xml);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(report);
        Assert.True(allocated <= budget, $"{file} allocated {allocated:N0} bytes (budget {budget:N0})");
    }
}
