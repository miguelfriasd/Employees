namespace Employees.Service.Tests;

public class EmployeeStructureTests
{
    [Fact]
    public void Build_NestsLinesInAreasWithCounts_OrderedAToZ()
    {
        var areas = EmployeeStructure.Build(
        [
            ("LP", "SEMI AUTOMATIC", 316),
            ("ASSY", "ASSEMBLY 2", 72),
            ("ASSY", "ASSEMBLY 1", 107),
            ("ASSY", "ASSEMBLY 10", 145),
        ]);

        Assert.Equal(["ASSY", "LP"], areas.Select(area => area.Name));
        var assy = areas[0];
        Assert.Equal(324, assy.Employees);
        Assert.Equal([("ASSEMBLY 1", 107), ("ASSEMBLY 10", 145), ("ASSEMBLY 2", 72)], assy.Lines.Select(line => (line.Name, line.Employees)));
    }

    [Fact]
    public void Build_MergesSpellingsThatDifferOnlyByCaseOrPadding_UnderTheCommonOne()
    {
        var areas = EmployeeStructure.Build(
        [
            ("ASSY", "ASSEMBLY 1", 100),
            ("assy ", "Assembly 1", 5),
            ("ASSY", "", 3),
        ]);

        var assy = Assert.Single(areas);
        Assert.Equal(("ASSY", 108), (assy.Name, assy.Employees));
        Assert.Equal([("", 3), ("ASSEMBLY 1", 105)], assy.Lines.Select(line => (line.Name, line.Employees)));
    }

    [Fact]
    public void Build_KeepsNoAplicaAndEmptyLines_ForTheCallerToDecide()
    {
        var areas = EmployeeStructure.Build([("TS", "No Aplica", 18)]);

        Assert.Equal("No Aplica", Assert.Single(Assert.Single(areas).Lines).Name);
        Assert.Empty(EmployeeStructure.Build([]));
    }
}
