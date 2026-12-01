using Microsoft.EntityFrameworkCore;

namespace Employees.Service;

public record ImportResult(int Created, int Updated, int Unchanged, IReadOnlyList<RowError> Errors);

// Applies an employee sheet to the database: new employee numbers are registered, existing ones
// are updated when a value differs. Employees missing from the file are left alone.
public class EmployeeImporter(EmployeesDbContext db, TimeProvider clock)
{
    public async Task<ImportResult> ImportAsync(Stream xlsx, CancellationToken cancellationToken)
    {
        var sheet = EmployeeSheetReader.Read(xlsx);

        var numbers = sheet.Employees.Select(e => e.EmployeeNumber).ToList();
        var existing = await db.Employees
            .Where(e => numbers.Contains(e.EmployeeNumber))
            .ToDictionaryAsync(e => e.EmployeeNumber, cancellationToken);

        int created = 0, updated = 0, unchanged = 0;
        var now = clock.GetUtcNow().UtcDateTime;

        foreach (var parsed in sheet.Employees)
        {
            if (!existing.TryGetValue(parsed.EmployeeNumber, out var employee))
            {
                db.Employees.Add(new Employee
                {
                    EmployeeNumber = parsed.EmployeeNumber,
                    FullName = parsed.FullName,
                    Department = parsed.Department,
                    Area = parsed.Area,
                    Line = parsed.Line,
                    Processes = parsed.Processes,
                    HireDate = parsed.HireDate,
                    UpdatedAtUtc = now,
                });
                created++;
                continue;
            }

            var changed =
                employee.FullName != parsed.FullName
                || employee.Department != parsed.Department
                || employee.Area != parsed.Area
                || employee.Line != parsed.Line
                || employee.Processes != parsed.Processes
                || employee.HireDate != parsed.HireDate;
            if (!changed)
            {
                unchanged++;
                continue;
            }

            employee.FullName = parsed.FullName;
            employee.Department = parsed.Department;
            employee.Area = parsed.Area;
            employee.Line = parsed.Line;
            employee.Processes = parsed.Processes;
            employee.HireDate = parsed.HireDate;
            employee.UpdatedAtUtc = now;
            updated++;
        }

        await db.SaveChangesAsync(cancellationToken);
        return new ImportResult(created, updated, unchanged, sheet.Errors);
    }
}
