using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Employees.Service;

// The database columns are datetime2 holding UTC, which SQL Server hands back as DateTimeKind.Unspecified: without this
// the API would serialise them without a "Z" and browsers would read them as local time. Reads are marked UTC,
// writes are converted to UTC first.
public sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    value => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc),
    value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
