using Microsoft.EntityFrameworkCore;

namespace Employees.Service;

public class EmployeesDbContext(DbContextOptions<EmployeesDbContext> options) : DbContext(options)
{
    public DbSet<Employee> Employees => Set<Employee>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Explicit, so the table is found in the same schema whichever login connects.
        modelBuilder.HasDefaultSchema("app");
        modelBuilder.Entity<Employee>(employee =>
        {
            employee.HasIndex(e => e.EmployeeNumber).IsUnique();
            employee.Property(e => e.FullName).HasMaxLength(200);
            employee.Property(e => e.Department).HasMaxLength(100);
            employee.Property(e => e.Area).HasMaxLength(100);
            employee.Property(e => e.Line).HasMaxLength(100);
            employee.Property(e => e.Processes).HasMaxLength(100);
        });
    }
}
