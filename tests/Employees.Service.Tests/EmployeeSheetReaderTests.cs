using ClosedXML.Excel;

namespace Employees.Service.Tests;

public class EmployeeSheetReaderTests
{
    private static MemoryStream Workbook(Action<IXLWorksheet> fill)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Sheet1");
        var headers = new[] { "Numero de Empleado", "Nombre Completo", "TURNO", "SUPERVISOR", "clasificacion", "DEP", "AREA", "Linea", "Procesos", "puesto", "Fecha Ingreso" };
        for (var i = 0; i < headers.Length; i++)
        {
            sheet.Cell(1, i + 1).Value = headers[i];
        }

        fill(sheet);
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void Reads_columns_A_B_F_G_H_I_K_and_trims_padding()
    {
        using var stream = Workbook(sheet =>
        {
            sheet.Cell(2, 1).Value = 93;
            sheet.Cell(2, 2).Value = "MORALES YEPIZ ALMA GUADALUPE";
            sheet.Cell(2, 3).Value = "Matutino";
            sheet.Cell(2, 6).Value = "PRODUCTION";
            sheet.Cell(2, 7).Value = "ASSY      ";
            sheet.Cell(2, 8).Value = "ASSEMBLY 1";
            sheet.Cell(2, 9).Value = "SUB";
            sheet.Cell(2, 11).Value = new DateTime(2026, 7, 1);
        });

        var result = EmployeeSheetReader.Read(stream);

        Assert.Empty(result.Errors);
        var employee = Assert.Single(result.Employees);
        Assert.Equal(93, employee.EmployeeNumber);
        Assert.Equal("MORALES YEPIZ ALMA GUADALUPE", employee.FullName);
        Assert.Equal("PRODUCTION", employee.Department);
        Assert.Equal("ASSY", employee.Area);
        Assert.Equal("ASSEMBLY 1", employee.Line);
        Assert.Equal("SUB", employee.Processes);
        Assert.Equal(new DateOnly(2026, 7, 1), employee.HireDate);
    }

    [Fact]
    public void Reports_bad_rows_and_keeps_the_good_ones()
    {
        using var stream = Workbook(sheet =>
        {
            sheet.Cell(2, 1).Value = 1;
            sheet.Cell(2, 2).Value = "First";
            sheet.Cell(3, 1).Value = "abc";
            sheet.Cell(3, 2).Value = "Not a number";
            sheet.Cell(4, 1).Value = 4;
            sheet.Cell(5, 1).Value = 1;
            sheet.Cell(5, 2).Value = "Duplicate";
        });

        var result = EmployeeSheetReader.Read(stream);

        Assert.Equal(1, Assert.Single(result.Employees).EmployeeNumber);
        Assert.Equal([3, 4, 5], result.Errors.Select(e => e.Row));
    }

    [Fact]
    public void Missing_hire_date_is_null()
    {
        using var stream = Workbook(sheet =>
        {
            sheet.Cell(2, 1).Value = 7;
            sheet.Cell(2, 2).Value = "No Date";
        });

        Assert.Null(Assert.Single(EmployeeSheetReader.Read(stream).Employees).HireDate);
    }

    [Fact]
    public void Real_sample_file_parses()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../../ALAS/Sample.xlsx");
        if (!File.Exists(path))
        {
            return;
        }

        using var stream = File.OpenRead(path);
        var employee = Assert.Single(EmployeeSheetReader.Read(stream).Employees);
        Assert.Equal(93, employee.EmployeeNumber);
        Assert.Equal("ASSY", employee.Area);
    }

    [Fact]
    public void Garbage_is_rejected_as_invalid_data()
    {
        using var stream = new MemoryStream("not a workbook"u8.ToArray());
        Assert.Throws<InvalidDataException>(() => EmployeeSheetReader.Read(stream));
    }
}
