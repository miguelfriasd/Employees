using Employees.Service;
using Employees.Service.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Data.SqlClient;

var builder = WebApplication.CreateBuilder(args);

// Docker secrets are mounted as files under /run/secrets; "__" in a filename is a section separator.
builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);

builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<EmployeesDbContext>(options =>
    options.UseSqlServer(BuildConnectionString(builder.Configuration)).UseSnakeCaseNamingConvention());
builder.Services.AddScoped<EmployeeImporter>();
builder.Services.AddEmployeesAuth(builder.Configuration);
// /health only says the process is up. It deliberately doesn't query the database: Docker polls it every few
// seconds, and the database is the DBA's server, not something to probe on a timer.
builder.Services.AddHealthChecks();

var app = builder.Build();

// Outside Development, signing in everyone as the mock user would be an open door: refuse to start without Authentik.
if (!app.Environment.IsDevelopment() && !app.Services.GetRequiredService<IOptions<OidcOptions>>().Value.Enabled)
{
    throw new InvalidOperationException("Oidc:Authority is required outside Development (without it everyone signs in as the mock DevUser).");
}

app.UseExceptionHandler();

// Requests reach the service as http://service:8080 through Traefik. PublicUrl (e.g. https://192.168.1.10:8445)
// restores the address the browser used, so the OpenID Connect redirect URIs point back to it and the session
// cookie is marked Secure.
if (builder.Configuration["PublicUrl"] is { Length: > 0 } publicUrl)
{
    var origin = new Uri(publicUrl);
    app.Use((context, next) =>
    {
        context.Request.Scheme = origin.Scheme;
        context.Request.Host = HostString.FromUriComponent(origin);
        return next();
    });
}

app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});

// A cross-site form post can't set this header without a CORS preflight, which is never granted.
app.Use(async (context, next) =>
{
    if (!HttpMethods.IsGet(context.Request.Method)
        && !HttpMethods.IsHead(context.Request.Method)
        && context.Request.Path.StartsWithSegments("/api")
        // Logout is a plain form post and only ends the session; the API key is not a browser session.
        && !context.Request.Path.Equals("/api/auth/logout", StringComparison.OrdinalIgnoreCase)
        && !context.Request.Headers.ContainsKey("X-Requested-With"))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

// No migrations: the schema belongs to whoever runs the database (scripts/employees-schema.sql); the
// service only reads and writes rows.

app.MapHealthChecks("/health");
app.MapAuthEndpoints();

var api = app.MapGroup("/api/employees").RequireAuthorization(Policies.Read);

api.MapGet("", async (
    EmployeesDbContext db,
    string? search,
    string? department,
    int page = 1,
    int pageSize = 25,
    CancellationToken cancellationToken = default) =>
{
    page = Math.Max(page, 1);
    pageSize = Math.Clamp(pageSize, 1, 200);

    var query = db.Employees.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(department))
    {
        query = query.Where(e => e.Department == department);
    }

    if (!string.IsNullOrWhiteSpace(search))
    {
        var term = search.Trim();
        var pattern = $"%{EscapeLike(term)}%";
        query = int.TryParse(term, out var number)
            ? query.Where(e => e.EmployeeNumber == number)
            : query.Where(e => EF.Functions.Like(e.FullName, pattern, "\\")
                || EF.Functions.Like(e.Line, pattern, "\\")
                || EF.Functions.Like(e.Area, pattern, "\\")
                || EF.Functions.Like(e.Processes, pattern, "\\"));
    }

    var total = await query.CountAsync(cancellationToken);
    var items = await query
        .OrderBy(e => e.EmployeeNumber)
        .Skip((page - 1) * pageSize)
        .Take(pageSize)
        .Select(e => new EmployeeResponse(e.EmployeeNumber, e.FullName, e.Department, e.Area, e.Line, e.Processes, e.HireDate))
        .ToListAsync(cancellationToken);

    return new PagedResponse<EmployeeResponse>(items, total, page, pageSize);
});

api.MapGet("summary", async (EmployeesDbContext db, CancellationToken cancellationToken) =>
{
    var total = await db.Employees.CountAsync(cancellationToken);
    var departments = await db.Employees
        .GroupBy(e => e.Department)
        .OrderBy(g => g.Key)
        .Select(g => new CountResponse(g.Key, g.Count()))
        .ToListAsync(cancellationToken);
    var lines = await db.Employees
        .GroupBy(e => e.Line)
        .OrderBy(g => g.Key)
        .Select(g => new CountResponse(g.Key, g.Count()))
        .ToListAsync(cancellationToken);
    var lastUpdate = await db.Employees.MaxAsync(e => (DateTime?)e.UpdatedAtUtc, cancellationToken);
    return new SummaryResponse(total, departments, lines, lastUpdate);
});

// How the plant is organised: each area with its lines and head counts, so other apps don't have to
// read every employee to learn it.
api.MapGet("structure", async (EmployeesDbContext db, CancellationToken cancellationToken) =>
{
    var rows = await db.Employees
        .GroupBy(e => new { e.Area, e.Line })
        .Select(g => new { g.Key.Area, g.Key.Line, Count = g.Count() })
        .ToListAsync(cancellationToken);
    return new StructureResponse(EmployeeStructure.Build(rows.Select(row => (row.Area, row.Line, row.Count))));
});

// The Excel file has no fixed size, but a few thousand rows is well under 1 MB.
api.MapPost("import", async (
    IFormFile file,
    EmployeeImporter importer,
    CancellationToken cancellationToken) =>
{
    if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
    {
        return Results.Problem("Upload an Excel .xlsx file.", statusCode: StatusCodes.Status400BadRequest);
    }

    try
    {
        await using var stream = file.OpenReadStream();
        return Results.Ok(await importer.ImportAsync(stream, cancellationToken));
    }
    catch (InvalidDataException)
    {
        return Results.Problem("The file is not a valid .xlsx workbook.", statusCode: StatusCodes.Status400BadRequest);
    }
}).DisableAntiforgery().RequireAuthorization(Policies.Import).WithMetadata(new RequestSizeLimitAttribute(10 * 1024 * 1024));

app.Run();

static string EscapeLike(string value) =>
    value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

static string BuildConnectionString(IConfiguration configuration)
{
    var section = configuration.GetSection("ConnectionStrings:Database");
    var passwordFile = section["PasswordFile"];
    var port = int.TryParse(section["Port"], out var parsed) ? parsed : 1433;
    return new SqlConnectionStringBuilder
    {
        DataSource = $"{section["Host"] ?? "localhost"},{port}",
        InitialCatalog = section["Database"] ?? "PLANT_HR",
        UserID = section["Username"] ?? "",
        Password = !string.IsNullOrEmpty(passwordFile) ? File.ReadAllText(passwordFile).Trim() : section["Password"],
        // Encrypted unless told otherwise; TrustServerCertificate only for a server whose certificate
        // isn't signed by a CA the container trusts (dev containers, internal CAs).
        Encrypt = !bool.TryParse(section["Encrypt"], out var encrypt) || encrypt,
        TrustServerCertificate = bool.TryParse(section["TrustServerCertificate"], out var trust) && trust,
    }.ConnectionString;
}

internal record EmployeeResponse(int EmployeeNumber, string FullName, string Department, string Area, string Line, string Processes, DateOnly? HireDate);

internal record PagedResponse<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

internal record CountResponse(string Name, int Count);

internal record StructureResponse(IReadOnlyList<StructureArea> Areas);

internal record SummaryResponse(int Total, IReadOnlyList<CountResponse> Departments, IReadOnlyList<CountResponse> Lines, DateTime? LastUpdatedUtc);
