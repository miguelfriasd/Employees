namespace Employees.Service;

public class Employee
{
    public int Id { get; set; }

    // "Numero de Empleado" (column A): the key the Excel file is matched on.
    public int EmployeeNumber { get; set; }

    // "Nombre Completo" (B)
    public string FullName { get; set; } = "";

    // "DEP" (F)
    public string Department { get; set; } = "";

    // "AREA" (G)
    public string Area { get; set; } = "";

    // "Linea" (H)
    public string Line { get; set; } = "";

    // "Procesos" (I)
    public string Processes { get; set; } = "";

    // "Fecha Ingreso" (K)
    public DateOnly? HireDate { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
