namespace Employees.Service;

public record StructureLine(string Name, int Employees);

public record StructureArea(string Name, int Employees, IReadOnlyList<StructureLine> Lines);

// The areas employees are in and the lines inside each, with head counts: what other apps need to
// know about how the plant is organised, without reading every employee.
public static class EmployeeStructure
{
    // Rows are (area, line, employees) as stored. Spellings that differ only by case or padding are one area/line,
    // named as the most common spelling; areas and lines are ordered A to Z.
    public static IReadOnlyList<StructureArea> Build(IEnumerable<(string Area, string Line, int Employees)> rows)
    {
        return rows
            .GroupBy(row => row.Area.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(area =>
            {
                var lines = area
                    .GroupBy(row => row.Line.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(line => new StructureLine(MostCommon(line, row => row.Line.Trim()), line.Sum(row => row.Employees)))
                    .OrderBy(line => line.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return new StructureArea(MostCommon(area, row => row.Area.Trim()), lines.Sum(line => line.Employees), lines);
            })
            .OrderBy(area => area.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string MostCommon(IEnumerable<(string Area, string Line, int Employees)> group, Func<(string Area, string Line, int Employees), string> name) =>
        group.GroupBy(name).OrderByDescending(spelling => spelling.Sum(row => row.Employees)).ThenBy(spelling => spelling.Key, StringComparer.Ordinal).First().Key;
}
