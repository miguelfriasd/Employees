-- The Employees service's table (SQL Server, schema [app]). There are no EF migrations: this file is the schema,
-- kept in step with the model by hand (`dotnet ef dbcontext script` prints the current one to compare). It only
-- creates what is missing, so it is safe to run again; it never alters or drops. ALAS's tables are in the same
-- database (the ALAS repo's db/schema.sql, run after this file) and ALAS reads this table, so renaming or retyping
-- its columns breaks ALAS: change them together.
-- Run with sqlcmd -I -b -d <database> -i scripts/employees-schema.sql (GO separates batches), or let the database owner run it.

-- Filtered indexes need QUOTED_IDENTIFIER ON, which sqlcmd turns off unless it runs with -I.
SET QUOTED_IDENTIFIER ON;
GO

IF SCHEMA_ID(N'app') IS NULL EXEC(N'CREATE SCHEMA [app];');
GO

IF OBJECT_ID(N'[app].[employees]', N'U') IS NULL
CREATE TABLE [app].[employees] (
    [id] int NOT NULL IDENTITY,
    [employee_number] int NOT NULL,
    [full_name] nvarchar(200) NOT NULL,
    [department] nvarchar(100) NOT NULL,
    [area] nvarchar(100) NOT NULL,
    [line] nvarchar(100) NOT NULL,
    [processes] nvarchar(100) NOT NULL,
    [hire_date] date NULL,
    [updated_at_utc] datetime2 NOT NULL,
    CONSTRAINT [pk_employees] PRIMARY KEY ([id])
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_employees_employee_number' AND object_id = OBJECT_ID(N'[app].[employees]'))
CREATE UNIQUE INDEX [ix_employees_employee_number] ON [app].[employees] ([employee_number]);
GO
