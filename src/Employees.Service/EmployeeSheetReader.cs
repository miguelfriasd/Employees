using ClosedXML.Excel;

namespace Employees.Service;

public record ParsedEmployee(
    int Row,
    int EmployeeNumber,
    string FullName,
    string Department,
    string Area,
    string Line,
    string Processes,
    DateOnly? HireDate);

public record RowError(int Row, string Message);

public record SheetReadResult(IReadOnlyList<ParsedEmployee> Employees, IReadOnlyList<RowError> Errors);

// Reads the employee list from the first worksheet. Columns are taken by position (the headers
// are in Spanish and the file has many more columns than this service keeps):
// A Employee Number, B Full Name, F Department, G Area, H Line, I Processes, K Hire Date.
public static class EmployeeSheetReader
{
    private const int NumberColumn = 1;      // A
    private const int NameColumn = 2;        // B
    private const int DepartmentColumn = 6;  // F
    private const int AreaColumn = 7;        // G
    private const int LineColumn = 8;        // H
    private const int ProcessesColumn = 9;   // I
    private const int HireDateColumn = 11;   // K

    public static SheetReadResult Read(Stream xlsx)
    {
        using var workbook = Open(xlsx);
        var sheet = workbook.Worksheets.First();

        var employees = new List<ParsedEmployee>();
        var errors = new List<RowError>();
        var seen = new Dictionary<int, int>();

        // Row 1 is the header.
        foreach (var row in sheet.RowsUsed().Where(r => r.RowNumber() > 1))
        {
            var rowNumber = row.RowNumber();
            var numberCell = row.Cell(NumberColumn);
            var name = Text(row, NameColumn);

            if (numberCell.IsEmpty() && name.Length == 0)
            {
                continue;
            }

            if (!TryReadNumber(numberCell, out var number))
            {
                errors.Add(new RowError(rowNumber, "Employee Number is missing or not a whole number."));
                continue;
            }

            if (name.Length == 0)
            {
                errors.Add(new RowError(rowNumber, $"Full Name is missing for employee {number}."));
                continue;
            }

            if (seen.TryGetValue(number, out var firstRow))
            {
                errors.Add(new RowError(rowNumber, $"Employee {number} already appears on row {firstRow}."));
                continue;
            }

            seen[number] = rowNumber;
            employees.Add(new ParsedEmployee(
                rowNumber,
                number,
                name,
                Text(row, DepartmentColumn),
                Text(row, AreaColumn),
                Text(row, LineColumn),
                Text(row, ProcessesColumn),
                ReadDate(row.Cell(HireDateColumn))));
        }

        return new SheetReadResult(employees, errors);
    }

    // ClosedXML surfaces a bad file as several unrelated exception types; callers only need to know it isn't a workbook.
    private static XLWorkbook Open(Stream xlsx)
    {
        try
        {
            return new XLWorkbook(xlsx);
        }
        catch (Exception exception)
        {
            throw new InvalidDataException("The file is not a valid .xlsx workbook.", exception);
        }
    }

    // The source pads some values with spaces ("ASSY      ").
    private static string Text(IXLRow row, int column) => row.Cell(column).GetFormattedString().Trim();

    private static bool TryReadNumber(IXLCell cell, out int number)
    {
        number = 0;
        if (cell.TryGetValue<double>(out var value) && value > 0 && value == Math.Floor(value) && value <= int.MaxValue)
        {
            number = (int)value;
            return true;
        }

        return int.TryParse(cell.GetString().Trim(), out number) && number > 0;
    }

    private static DateOnly? ReadDate(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return null;
        }

        if (cell.TryGetValue<DateTime>(out var date))
        {
            return DateOnly.FromDateTime(date);
        }

        return DateOnly.TryParse(cell.GetString().Trim(), out var parsed) ? parsed : null;
    }
}
